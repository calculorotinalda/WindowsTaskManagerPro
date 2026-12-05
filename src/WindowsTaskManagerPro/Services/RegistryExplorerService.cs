using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using WindowsTaskManagerPro.Models;

namespace WindowsTaskManagerPro.Services;

public class RegistryExplorerService
{
    public const string TaskCacheTreeSubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree";
    public const string TaskCacheTasksSubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tasks";

    private readonly LoggingService _logging;
    private readonly SecurityService _security;

    public RegistryExplorerService(LoggingService logging, SecurityService security)
    {
        _logging = logging;
        _security = security;
    }

    public Task<RegistryDiagnosticsResult> ScanAndDiagnoseAsync(IReadOnlyList<ScheduledTaskItem> schedulerTasks)
    {
        return Task.Run(() =>
        {
            var result = new RegistryDiagnosticsResult { ScannedAt = DateTime.Now };
            var treeMap = new Dictionary<string, (string Guid, RegistryTreeNode Node)>(StringComparer.OrdinalIgnoreCase);
            var tasksKeyMap = new Dictionary<string, (string? PathValue, RegistryTreeNode Node)>(StringComparer.OrdinalIgnoreCase);
            var schedulerMap = schedulerTasks.ToDictionary(t => t.Path, t => t, StringComparer.OrdinalIgnoreCase);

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

                    foreach (var guidName in tasksKey.GetSubKeyNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            using var sub = tasksKey.OpenSubKey(guidName, false);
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
                            var pathVal = sub.GetValue("Path") as string;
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

                bool schedExists = schedulerMap.TryGetValue(taskPath, out var schedTask);
                if (schedExists) matchedSchedulerPaths.Add(taskPath);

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
                if (schedExists) matchedSchedulerPaths.Add(NormalizeTaskPath(pathVal!));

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
                    SchedulerState = schedExists ? schedulerMap[NormalizeTaskPath(pathVal!)].StateDisplay : "—",
                    Status = "OrphanTasks",
                    StatusDisplay = "Órfã em Tasks",
                    Details = $"A chave Tasks\\{kv.Key} não tem nenhuma entrada correspondente em TaskCache\\Tree."
                });
            }

            // 5. Tasks in Scheduler not found in Registry (rare or access-restricted)
            foreach (var st in schedulerTasks.OrderBy(t => t.Path, StringComparer.OrdinalIgnoreCase))
            {
                if (matchedSchedulerPaths.Contains(st.Path)) continue;
                result.MissingInRegistryCount++;
                result.Links.Add(new RegistryTaskLinkItem
                {
                    TaskPath = st.Path,
                    TaskGuid = "—",
                    TreeKeyExists = false,
                    TasksKeyExists = false,
                    SchedulerExists = true,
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
                $"Analisadas {result.TotalTreeEntries} entradas Tree e {result.TotalTasksKeys} chaves Tasks ({result.TotalIssues} ocorrência(s)).",
                isElevated: _security.IsAdministrator);

            return result;
        });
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

                var guidVal = sub.GetValue("Id") as string;
                var childNode = new RegistryTreeNode
                {
                    Name = subName,
                    RelativePath = childRel,
                    FullRegistryPath = $@"HKLM\{TaskCacheTreeSubKey}{childRel}",
                    Section = "Tree",
                    TaskGuid = guidVal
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
            RegistryValueKind.MultiString when val is string[] arr => string.Join(" | ", arr),
            RegistryValueKind.DWord => $"{val} (0x{Convert.ToInt32(val):X8})",
            RegistryValueKind.QWord => $"{val} (0x{Convert.ToInt64(val):X16})",
            _ => val.ToString() ?? string.Empty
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
        var p = path.Trim();
        return p.StartsWith("\\") ? p : "\\" + p;
    }
}
