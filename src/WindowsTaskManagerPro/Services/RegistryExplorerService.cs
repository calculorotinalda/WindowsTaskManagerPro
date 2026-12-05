using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.TaskScheduler;
using WindowsTaskManagerPro.Models;
using Task = System.Threading.Tasks.Task;

namespace WindowsTaskManagerPro.Services;

public class RegistryExplorerService
{
    public const string TaskCacheTreeSubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree";
    public const string TaskCacheTasksSubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tasks";

    private static readonly IntPtr HKEY_LOCAL_MACHINE = new(unchecked((int)0x80000002));
    private const uint KEY_READ = 0x00020019;
    private const uint DELETE = 0x00010000;
    private const uint KEY_WOW64_64KEY = 0x0100;
    private const int ERROR_SUCCESS = 0;
    private const int ERROR_FILE_NOT_FOUND = 2;
    private const int ERROR_ACCESS_DENIED = 5;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern int RegOpenKeyExW(
        IntPtr hKey,
        string lpSubKey,
        uint ulOptions,
        uint samDesired,
        out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern int RegDeleteTreeW(
        IntPtr hKey,
        string? lpSubKey);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern int RegDeleteKeyExW(
        IntPtr hKey,
        string lpSubKey,
        uint samDesired,
        uint reserved);

    [DllImport("advapi32.dll", SetLastError = false)]
    private static extern int RegCloseKey(IntPtr hKey);

    private readonly LoggingService _logging;
    private readonly SecurityService _security;

    public RegistryExplorerService(LoggingService logging, SecurityService security)
    {
        _logging = logging;
        _security = security;
    }

    private static string CleanRegString(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        return raw.Trim('\0', ' ', '\t', '\r', '\n');
    }

    public Task<RegistryDiagnosticsResult> ScanAndDiagnoseAsync(IReadOnlyList<ScheduledTaskItem> schedulerTasks)
    {
        return Task.Run(() =>
        {
            var result = new RegistryDiagnosticsResult { ScannedAt = DateTime.Now };
            var treeMap = new Dictionary<string, (string Guid, RegistryTreeNode Node)>(StringComparer.OrdinalIgnoreCase);
            var tasksKeyMap = new Dictionary<string, (string PathValue, RegistryTreeNode Node)>(StringComparer.OrdinalIgnoreCase);
            var schedulerMap = schedulerTasks.ToDictionary(t => NormalizeTaskPath(t.Path), t => t, StringComparer.OrdinalIgnoreCase);

            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

            // 1. Scan TaskCache\Tree
            try
            {
                using var treeKey = hklm.OpenSubKey(TaskCacheTreeSubKey, false);
                if (treeKey != null)
                {
                    var rootTreeNode = new RegistryTreeNode
                    {
                        Name = "TaskCache\\Tree",
                        RelativePath = "\\",
                        FullRegistryPath = $@"HKLM\{TaskCacheTreeSubKey}",
                        Section = "Tree",
                        IsExpanded = true
                    };
                    ReadValues(treeKey, rootTreeNode);
                    TraverseTreeKey(treeKey, "", rootTreeNode, treeMap, result.AccessWarnings);
                    result.TreeRoots.Add(rootTreeNode);
                }
                else
                {
                    result.AccessWarnings.Add($"Chave não encontrada ou inacessível: HKLM\\{TaskCacheTreeSubKey}");
                }
            }
            catch (Exception ex)
            {
                result.AccessWarnings.Add($"Erro ao ler TaskCache\\Tree: {ex.Message}");
                _logging.LogWarn("Registo", "Erro ao aceder a TaskCache\\Tree", ex.Message);
            }

            // 2. Scan TaskCache\Tasks
            try
            {
                using var tasksKey = hklm.OpenSubKey(TaskCacheTasksSubKey, false);
                if (tasksKey != null)
                {
                    var rootTasksNode = new RegistryTreeNode
                    {
                        Name = "TaskCache\\Tasks",
                        RelativePath = "\\",
                        FullRegistryPath = $@"HKLM\{TaskCacheTasksSubKey}",
                        Section = "Tasks",
                        IsExpanded = true
                    };
                    ReadValues(tasksKey, rootTasksNode);

                    foreach (var rawGuidName in tasksKey.GetSubKeyNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                    {
                        var guidName = CleanRegString(rawGuidName);
                        try
                        {
                            using var sub = tasksKey.OpenSubKey(rawGuidName, false);
                            if (sub == null) continue;

                            var node = new RegistryTreeNode
                            {
                                Name = guidName,
                                RelativePath = guidName,
                                FullRegistryPath = $@"HKLM\{TaskCacheTasksSubKey}\{guidName}",
                                Section = "Tasks",
                                TaskGuid = guidName
                            };
                            ReadValues(sub, node);
                            var pathVal = CleanRegString(sub.GetValue("Path") as string);
                            tasksKeyMap[guidName] = (pathVal, node);
                            rootTasksNode.Children.Add(node);
                        }
                        catch (UnauthorizedAccessException)
                        {
                            result.AccessWarnings.Add($"Acesso negado à chave Tasks\\{guidName}");
                        }
                        catch (Exception ex)
                        {
                            result.AccessWarnings.Add($"Erro em Tasks\\{guidName}: {ex.Message}");
                        }
                    }

                    result.TasksRoots.Add(rootTasksNode);
                }
                else
                {
                    result.AccessWarnings.Add($"Chave não encontrada ou inacessível: HKLM\\{TaskCacheTasksSubKey}");
                }
            }
            catch (Exception ex)
            {
                result.AccessWarnings.Add($"Erro ao ler TaskCache\\Tasks: {ex.Message}");
                _logging.LogWarn("Registo", "Erro ao aceder a TaskCache\\Tasks", ex.Message);
            }

            result.TotalTreeEntries = treeMap.Count;
            result.TotalTasksKeys = tasksKeyMap.Count;

            // 3. Cross-reference Tree <-> Tasks <-> Task Scheduler API
            var matchedGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var matchedSchedulerPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in treeMap.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                var taskPath = kv.Key;
                var (guid, treeNode) = kv.Value;

                bool tasksExists = !string.IsNullOrWhiteSpace(guid) && tasksKeyMap.ContainsKey(guid);
                if (tasksExists) matchedGuids.Add(guid);

                bool schedExists = schedulerMap.TryGetValue(NormalizeTaskPath(taskPath), out var schedTask);
                if (schedExists) matchedSchedulerPaths.Add(NormalizeTaskPath(taskPath));

                string status;
                string statusDisplay;
                string details;

                if (!tasksExists)
                {
                    status = "OrphanTree";
                    statusDisplay = "Órfã em Tree";
                    details = $"A entrada Tree aponta para o GUID {guid}, que não existe em TaskCache\\Tasks.";
                    result.OrphanTreeCount++;
                    treeNode.HasDiagnosticIssue = true;
                    treeNode.DiagnosticBadge = "Órfã";
                }
                else
                {
                    var (regTaskPath, tasksNode) = tasksKeyMap[guid];
                    bool pathMismatch = !string.IsNullOrWhiteSpace(regTaskPath) &&
                                        !NormalizeTaskPath(regTaskPath).Equals(NormalizeTaskPath(taskPath), StringComparison.OrdinalIgnoreCase);

                    if (pathMismatch)
                    {
                        status = "Inconsistent";
                        statusDisplay = "Inconsistente";
                        details = $"O valor Path em Tasks\\{guid} ('{regTaskPath}') difere do caminho em Tree ('{taskPath}').";
                        result.InconsistentCount++;
                        treeNode.HasDiagnosticIssue = true;
                        treeNode.DiagnosticBadge = "Inconsistente";
                        tasksNode.HasDiagnosticIssue = true;
                        tasksNode.DiagnosticBadge = "Inconsistente";
                    }
                    else if (!schedExists)
                    {
                        status = "MissingInScheduler";
                        statusDisplay = "Ausente/Restrita no Agendador";
                        details = _security.IsAdministrator
                            ? "Entrada presente em Tree e Tasks, mas não retornada pela API do Agendador."
                            : "Presente no Registo, mas pode requerer privilégios de Administrador para ser visível no Agendador.";
                        result.MissingInSchedulerCount++;
                        treeNode.HasDiagnosticIssue = true;
                        treeNode.DiagnosticBadge = "Sem API";
                    }
                    else
                    {
                        status = "OK";
                        statusDisplay = "Consistente";
                        details = "Correspondência validada entre Tree, Tasks e API oficial do Agendador.";
                        result.ConsistentCount++;
                    }
                }

                result.Links.Add(new RegistryTaskLinkItem
                {
                    TaskPath = taskPath,
                    TaskGuid = guid,
                    TreeKeyExists = true,
                    TasksKeyExists = tasksExists,
                    SchedulerExists = schedExists,
                    IsSystemCritical = _security.IsCriticalSystemTask(taskPath, schedTask?.Author ?? "", schedTask?.UserId ?? ""),
                    SchedulerState = schedTask?.StateDisplay ?? "—",
                    Status = status,
                    StatusDisplay = statusDisplay,
                    Details = details
                });
            }

            // 4. Orphan entries in Tasks\{GUID} without Tree reference
            foreach (var kv in tasksKeyMap.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (matchedGuids.Contains(kv.Key)) continue;
                var (pathVal, tasksNode) = kv.Value;
                var displayPath = string.IsNullOrWhiteSpace(pathVal) ? "(Sem caminho associado)" : pathVal;
                bool schedExists = !string.IsNullOrWhiteSpace(pathVal) && schedulerMap.TryGetValue(NormalizeTaskPath(pathVal), out var schedTask);
                if (schedExists) matchedSchedulerPaths.Add(NormalizeTaskPath(pathVal));

                result.OrphanTasksCount++;
                tasksNode.HasDiagnosticIssue = true;
                tasksNode.DiagnosticBadge = "Órfã";

                result.Links.Add(new RegistryTaskLinkItem
                {
                    TaskPath = displayPath,
                    TaskGuid = kv.Key,
                    TreeKeyExists = false,
                    TasksKeyExists = true,
                    SchedulerExists = schedExists,
                    IsSystemCritical = _security.IsCriticalSystemTask(displayPath, "", ""),
                    SchedulerState = schedExists ? schedulerMap[NormalizeTaskPath(pathVal)].StateDisplay : "—",
                    Status = "OrphanTasks",
                    StatusDisplay = "Órfã em Tasks",
                    Details = $"A chave Tasks\\{kv.Key} não tem nenhuma entrada correspondente em TaskCache\\Tree."
                });
            }

            // 5. Tasks in Scheduler not found in Registry
            foreach (var st in schedulerTasks.OrderBy(t => t.Path, StringComparer.OrdinalIgnoreCase))
            {
                if (matchedSchedulerPaths.Contains(NormalizeTaskPath(st.Path))) continue;
                result.MissingInRegistryCount++;
                result.Links.Add(new RegistryTaskLinkItem
                {
                    TaskPath = st.Path,
                    TaskGuid = "—",
                    TreeKeyExists = false,
                    TasksKeyExists = false,
                    SchedulerExists = true,
                    IsSystemCritical = st.IsSystemCritical,
                    SchedulerState = st.StateDisplay,
                    Status = "MissingInRegistry",
                    StatusDisplay = "Ausente no Registo",
                    Details = "Tarefa visível na API do Agendador, mas sem entrada legível em TaskCache\\Tree."
                });
            }

            _logging.RecordActivity(
                "Registo",
                "Diagnóstico TaskCache",
                $@"HKLM\{TaskCacheTreeSubKey}",
                result.TotalIssues == 0 ? "Sucesso" : "Aviso",
                $"Analisadas {result.TotalTreeEntries} entradas Tree e {result.TotalTasksKeys} chaves Tasks ({result.ConsistentCount} consistentes, {result.TotalIssues} ocorrência(s)).",
                isElevated: _security.IsAdministrator);

            return result;
        });
    }

    public Task<string> DeleteTaskFromRegistryAsync(
        string? taskPath,
        string? taskGuid,
        bool deleteFromSchedulerIfPresent = true,
        string? backupDirectory = null)
    {
        return Task.Run(() =>
        {
            if (!_security.IsAdministrator)
                throw new UnauthorizedAccessException("É necessário executar a aplicação como Administrador para apagar chaves do Registo (HKLM\\...\\TaskCache).");

            var cleanPath = NormalizeTaskPath(taskPath ?? string.Empty);
            var hasValidPath = !string.IsNullOrWhiteSpace(taskPath) &&
                               !taskPath.StartsWith("(Sem", StringComparison.OrdinalIgnoreCase) &&
                               cleanPath != "\\";
            var cleanGuid = CleanRegString(taskGuid);
            var hasValidGuid = !string.IsNullOrWhiteSpace(cleanGuid) && cleanGuid != "—";

            if (!hasValidPath && !hasValidGuid)
                throw new ArgumentException("Não existe um caminho Tree nem um GUID Tasks válido para eliminar.");

            var removedParts = new List<string>();
            var backupFiles = new List<string>();

            // Discover linked GUID before removing anything via API
            using var hklmRead = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            if (hasValidPath && !hasValidGuid)
            {
                var relTreeSub = cleanPath.Trim('\\');
                using var existingNode = hklmRead.OpenSubKey($@"{TaskCacheTreeSubKey}\{relTreeSub}", false);
                var discoveredGuid = CleanRegString(existingNode?.GetValue("Id") as string);
                if (!string.IsNullOrWhiteSpace(discoveredGuid))
                {
                    cleanGuid = discoveredGuid;
                    hasValidGuid = true;
                }
            }

            // 1. Optional .reg + XML backup before deletion
            if (!string.IsNullOrWhiteSpace(backupDirectory))
            {
                var regBackupDir = Path.Combine(backupDirectory, "RegistryBackups");
                Directory.CreateDirectory(regBackupDir);
                var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var safeLabel = SanitizeFileName(hasValidPath ? cleanPath.Trim('\\').Replace('\\', '_') : cleanGuid);

                if (hasValidPath)
                {
                    var treeRegKey = $@"HKLM\{TaskCacheTreeSubKey}\{cleanPath.Trim('\\')}";
                    var regFile = Path.Combine(regBackupDir, $"Tree_{safeLabel}_{stamp}.reg");
                    if (TryExportRegKey(treeRegKey, regFile))
                        backupFiles.Add(regFile);
                }
                if (hasValidGuid)
                {
                    var tasksRegKey = $@"HKLM\{TaskCacheTasksSubKey}\{cleanGuid}";
                    var regFile = Path.Combine(regBackupDir, $"Tasks_{SanitizeFileName(cleanGuid)}_{stamp}.reg");
                    if (TryExportRegKey(tasksRegKey, regFile))
                        backupFiles.Add(regFile);
                }

                if (hasValidPath)
                {
                    try
                    {
                        using var ts = new TaskService();
                        var existingTask = ts.GetTask(cleanPath);
                        if (existingTask != null)
                        {
                            var xmlFile = Path.Combine(regBackupDir, $"Task_{safeLabel}_{stamp}.xml");
                            File.WriteAllText(xmlFile, existingTask.Xml, Encoding.Unicode);
                            backupFiles.Add(xmlFile);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            // 2. If registered in Windows Task Scheduler API, delete via official API first
            if (deleteFromSchedulerIfPresent && hasValidPath)
            {
                try
                {
                    using var ts = new TaskService();
                    var t = ts.GetTask(cleanPath);
                    if (t != null)
                    {
                        t.Folder.DeleteTask(t.Name, false);
                        removedParts.Add("Agendador (API)");
                    }
                }
                catch (Exception ex)
                {
                    _logging.LogWarn("Registo", $"Remoção via API para {cleanPath} falhou; a prosseguir com eliminação no Registo.", ex.Message);
                }
            }

            // 3. Delete remaining keys from HKLM (64-bit) using strictly KEY_READ | DELETE
            //    (Windows grants BUILTIN\Administrators "Delete, ReadKey" on TaskCache\Tree and TaskCache\Tasks,
            //     NOT KEY_WRITE, which is why RegistryKey.OpenSubKey(..., writable: true) fails.)
            var deletionErrors = new List<string>();

            if (hasValidPath)
            {
                var relTreeSub = cleanPath.Trim('\\');
                var fullTreeSub = $@"{TaskCacheTreeSubKey}\{relTreeSub}";
                if (RegistrySubKeyExists(hklmRead, fullTreeSub))
                {
                    var (deleted, errMsg) = DeleteHklmSubKeyTreeWithDeleteRight(TaskCacheTreeSubKey, relTreeSub);
                    if (deleted)
                        removedParts.Add($"Tree\\{relTreeSub}");
                    else if (!string.IsNullOrEmpty(errMsg))
                        deletionErrors.Add($"Tree\\{relTreeSub}: {errMsg}");
                }
            }

            if (hasValidGuid)
            {
                var fullTasksSub = $@"{TaskCacheTasksSubKey}\{cleanGuid}";
                if (RegistrySubKeyExists(hklmRead, fullTasksSub))
                {
                    var (deleted, errMsg) = DeleteHklmSubKeyTreeWithDeleteRight(TaskCacheTasksSubKey, cleanGuid);
                    if (deleted)
                        removedParts.Add($"Tasks\\{cleanGuid}");
                    else if (!string.IsNullOrEmpty(errMsg))
                        deletionErrors.Add($"Tasks\\{cleanGuid}: {errMsg}");
                }
            }

            var targetLabel = hasValidPath ? cleanPath : cleanGuid;
            if (removedParts.Count == 0)
            {
                var reason = deletionErrors.Count > 0
                    ? string.Join(" | ", deletionErrors)
                    : $"Chave já inexistente ou sem permissão para '{targetLabel}'.";
                throw new InvalidOperationException(reason);
            }

            if (deletionErrors.Count > 0)
            {
                _logging.LogWarn("Registo", $"Eliminação parcial em '{targetLabel}'.", string.Join(" | ", deletionErrors));
            }

            var summary = $"Eliminado: {string.Join(", ", removedParts)}" +
                          (backupFiles.Count > 0 ? $" (Backup guardado: {backupFiles.Count} ficheiro(s))" : "");

            _logging.RecordActivity(
                "Registo",
                targetLabel,
                hasValidGuid ? $@"HKLM\{TaskCacheTasksSubKey}\{cleanGuid}" : $@"HKLM\{TaskCacheTreeSubKey}{cleanPath}",
                "Sucesso",
                summary,
                isElevated: _security.IsAdministrator);

            return summary;
        });
    }

    private static bool RegistrySubKeyExists(RegistryKey baseKey, string subKeyPath)
    {
        try
        {
            using var k = baseKey.OpenSubKey(subKeyPath, writable: false);
            return k != null;
        }
        catch
        {
            return true; // Assume present if read was restricted so delete attempt reports real status
        }
    }

    /// <summary>
    /// Deletes a subkey tree under HKLM using strictly KEY_READ | DELETE | KEY_WOW64_64KEY,
    /// matching the native ACL ("Delete, ReadKey") that Windows grants to BUILTIN\Administrators
    /// on Schedule\TaskCache\Tree and Schedule\TaskCache\Tasks.
    /// </summary>
    private static (bool Deleted, string? ErrorMessage) DeleteHklmSubKeyTreeWithDeleteRight(string parentSubKeyPath, string targetRelativeSubKey)
    {
        // Split targetRelativeSubKey into immediate parent + leaf so RegDeleteTreeW operates on the direct parent
        string openParent = parentSubKeyPath;
        string leaf = targetRelativeSubKey.Trim('\\');
        int lastSlash = leaf.LastIndexOf('\\');
        if (lastSlash > 0)
        {
            openParent = $@"{parentSubKeyPath}\{leaf[..lastSlash]}";
            leaf = leaf[(lastSlash + 1)..];
        }

        int openRc = RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            openParent,
            0,
            KEY_READ | DELETE | KEY_WOW64_64KEY,
            out IntPtr hParent);

        if (openRc == ERROR_FILE_NOT_FOUND)
            return (false, null);

        if (openRc != ERROR_SUCCESS)
        {
            var msg = openRc == ERROR_ACCESS_DENIED
                ? "Acesso negado pelo Windows (chave protegida por SYSTEM/TrustedInstaller)."
                : new Win32Exception(openRc).Message;
            return (false, msg);
        }

        try
        {
            int delRc = RegDeleteTreeW(hParent, leaf);
            if (delRc == ERROR_ACCESS_DENIED)
            {
                // Fallback for leaf keys with no subkeys where only DELETE is granted on the leaf
                delRc = RegDeleteKeyExW(hParent, leaf, KEY_WOW64_64KEY, 0);
            }
            if (delRc == ERROR_SUCCESS)
                return (true, null);
            if (delRc == ERROR_FILE_NOT_FOUND)
                return (false, null);

            var msg = delRc == ERROR_ACCESS_DENIED
                ? "Acesso negado pelo Windows (chave protegida por SYSTEM/TrustedInstaller)."
                : new Win32Exception(delRc).Message;
            return (false, msg);
        }
        finally
        {
            RegCloseKey(hParent);
        }
    }

    public Task<string> DeleteRegistryNodeAsync(RegistryTreeNode node, string? backupDirectory = null)
    {
        if (node == null)
            throw new ArgumentNullException(nameof(node));

        if (node.RelativePath == "\\" ||
            node.FullRegistryPath.Equals($@"HKLM\{TaskCacheTreeSubKey}", StringComparison.OrdinalIgnoreCase) ||
            node.FullRegistryPath.Equals($@"HKLM\{TaskCacheTasksSubKey}", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Operação bloqueada: não é permitido eliminar a chave raiz TaskCache\\Tree ou TaskCache\\Tasks.");
        }

        if (node.Section.Equals("Tree", StringComparison.OrdinalIgnoreCase))
        {
            return DeleteTaskFromRegistryAsync(node.RelativePath, node.TaskGuid, deleteFromSchedulerIfPresent: true, backupDirectory: backupDirectory);
        }
        else
        {
            var pathVal = node.Values.FirstOrDefault(v => v.Name.Equals("Path", StringComparison.OrdinalIgnoreCase))?.DataDisplay;
            return DeleteTaskFromRegistryAsync(pathVal, node.Name, deleteFromSchedulerIfPresent: true, backupDirectory: backupDirectory);
        }
    }

    private static bool TryExportRegKey(string fullRegPath, string destinationFile)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "reg.exe",
                Arguments = $"export \"{fullRegPath}\" \"{destinationFile}\" /y /reg:64",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(5000);
            return p?.ExitCode == 0 && File.Exists(destinationFile);
        }
        catch
        {
            return false;
        }
    }

    private void TraverseTreeKey(
        RegistryKey key,
        string relativePath,
        RegistryTreeNode parentNode,
        Dictionary<string, (string Guid, RegistryTreeNode Node)> treeMap,
        List<string> warnings)
    {
        foreach (var subName in key.GetSubKeyNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var childRel = string.IsNullOrEmpty(relativePath) ? $"\\{subName}" : $"{relativePath}\\{subName}";
            try
            {
                using var sub = key.OpenSubKey(subName, false);
                if (sub == null) continue;

                var guidVal = CleanRegString(sub.GetValue("Id") as string);
                var childNode = new RegistryTreeNode
                {
                    Name = subName,
                    RelativePath = childRel,
                    FullRegistryPath = $@"HKLM\{TaskCacheTreeSubKey}{childRel}",
                    Section = "Tree",
                    TaskGuid = string.IsNullOrEmpty(guidVal) ? null : guidVal
                };

                ReadValues(sub, childNode);

                if (!string.IsNullOrWhiteSpace(guidVal))
                {
                    treeMap[childRel] = (guidVal, childNode);
                }

                TraverseTreeKey(sub, childRel, childNode, treeMap, warnings);
                parentNode.Children.Add(childNode);
            }
            catch (UnauthorizedAccessException)
            {
                warnings.Add($"Acesso negado à chave Tree{childRel}");
            }
            catch (Exception ex)
            {
                warnings.Add($"Erro em Tree{childRel}: {ex.Message}");
            }
        }
    }

    private static void ReadValues(RegistryKey key, RegistryTreeNode node)
    {
        foreach (var valName in key.GetValueNames())
        {
            try
            {
                var kind = key.GetValueKind(valName);
                var val = key.GetValue(valName);
                string display = FormatRegistryValue(val, kind);

                node.Values.Add(new RegistryValueItem
                {
                    Name = string.IsNullOrEmpty(valName) ? "(Padrão)" : valName,
                    Kind = kind.ToString(),
                    DataDisplay = display
                });
            }
            catch (Exception ex)
            {
                node.Values.Add(new RegistryValueItem
                {
                    Name = string.IsNullOrEmpty(valName) ? "(Padrão)" : valName,
                    Kind = "Erro",
                    DataDisplay = ex.Message
                });
            }
        }
    }

    private static string FormatRegistryValue(object? val, RegistryValueKind kind)
    {
        if (val == null) return "(nulo)";
        return kind switch
        {
            RegistryValueKind.Binary when val is byte[] bytes =>
                bytes.Length <= 48
                    ? BitConverter.ToString(bytes).Replace("-", " ")
                    : $"{BitConverter.ToString(bytes, 0, 32).Replace("-", " ")} ... ({bytes.Length} bytes)",
            RegistryValueKind.MultiString when val is string[] arr => string.Join(" | ", arr.Select(CleanRegString)),
            RegistryValueKind.DWord => $"{val} (0x{Convert.ToInt32(val):X8})",
            RegistryValueKind.QWord => $"{val} (0x{Convert.ToInt64(val):X16})",
            _ => CleanRegString(val.ToString())
        };
    }

    public void ExportDiagnosticsReport(RegistryDiagnosticsResult diag, string filePath)
    {
        if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var payload = new
            {
                diag.ScannedAt,
                diag.TotalTreeEntries,
                diag.TotalTasksKeys,
                diag.ConsistentCount,
                diag.OrphanTreeCount,
                diag.OrphanTasksCount,
                diag.MissingInSchedulerCount,
                diag.MissingInRegistryCount,
                diag.InconsistentCount,
                diag.AccessWarnings,
                diag.Links
            };
            File.WriteAllText(filePath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        else if (filePath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new StringBuilder();
            sb.AppendLine("Caminho;GUID;ExisteTree;ExisteTasks;ExisteAgendador;EstadoAgendador;Diagnostico;Detalhes");
            foreach (var l in diag.Links)
            {
                sb.AppendLine($"\"{l.TaskPath}\";\"{l.TaskGuid}\";{l.TreeKeyExists};{l.TasksKeyExists};{l.SchedulerExists};\"{l.SchedulerState}\";\"{l.StatusDisplay}\";\"{l.Details.Replace("\"", "\"\"")}\"");
            }
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
        }
        else
        {
            var sb = new StringBuilder();
            sb.AppendLine("======================================================================");
            sb.AppendLine("WINDOWS TASK MANAGER PRO — RELATORIO DE DIAGNOSTICO DO REGISTO");
            sb.AppendLine($"Data/Hora: {diag.ScannedAt:dd/MM/yyyy HH:mm:ss}");
            sb.AppendLine("======================================================================");
            sb.AppendLine($"Entradas TaskCache\\Tree : {diag.TotalTreeEntries}");
            sb.AppendLine($"Chaves TaskCache\\Tasks  : {diag.TotalTasksKeys}");
            sb.AppendLine($"Consistentes            : {diag.ConsistentCount}");
            sb.AppendLine($"Orfas em Tree           : {diag.OrphanTreeCount}");
            sb.AppendLine($"Orfas em Tasks          : {diag.OrphanTasksCount}");
            sb.AppendLine($"Ausentes no Agendador   : {diag.MissingInSchedulerCount}");
            sb.AppendLine($"Ausentes no Registo     : {diag.MissingInRegistryCount}");
            sb.AppendLine($"Inconsistentes          : {diag.InconsistentCount}");
            sb.AppendLine();
            sb.AppendLine("--- DETALHE DAS ASSOCIACOES ---");
            foreach (var l in diag.Links)
            {
                sb.AppendLine($"[{l.StatusDisplay}] {l.TaskPath} | GUID: {l.TaskGuid} | {l.Details}");
            }
            File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
        }

        _logging.RecordActivity("Registo", "Exportação de Diagnóstico", filePath, "Sucesso",
            $"Relatório do Registo exportado para {filePath}.", isElevated: _security.IsAdministrator);
    }

    private static string NormalizeTaskPath(string path)
    {
        var p = CleanRegString(path);
        if (string.IsNullOrEmpty(p)) return string.Empty;
        return p.StartsWith("\\") ? p : "\\" + p;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Length > 80 ? name[..80] : name;
    }
}
