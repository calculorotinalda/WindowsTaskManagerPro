using System.Diagnostics;
using System.Security.Principal;

namespace WindowsTaskManagerPro.Services;

public class SecurityService
{
    private static readonly string[] CriticalPathPrefixes =
    {
        @"\Microsoft\Windows\",
        @"\Microsoft\XblGameSave\",
        @"\Microsoft\Windows Defender\",
        @"\Microsoft\VisualStudio\Updates\"
    };

    private static readonly string[] CriticalKeywords =
    {
        "Windows Defender",
        "UpdateOrchestrator",
        "WindowsUpdate",
        "SystemRestore",
        "BitLocker",
        "Time Synchronization",
        "SynchronizeTime",
        "TaskScheduler",
        "MemoryDiagnostic",
        "DiskDiagnostic",
        "Chkdsk",
        "Defrag",
        "Plug and Play",
        "Power Efficiency",
        "Wininit",
        "SvcRestartTask"
    };

    public bool IsAdministrator
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    public string CurrentUserName
    {
        get
        {
            try
            {
                return WindowsIdentity.GetCurrent().Name;
            }
            catch
            {
                return $"{Environment.UserDomainName}\\{Environment.UserName}";
            }
        }
    }

    public bool IsCriticalSystemTask(string taskPath, string author, string userId)
    {
        if (string.IsNullOrWhiteSpace(taskPath)) return false;

        foreach (var prefix in CriticalPathPrefixes)
        {
            if (taskPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (var keyword in CriticalKeywords)
        {
            if (taskPath.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (!string.IsNullOrWhiteSpace(author) &&
            (author.Contains("Microsoft Corporation", StringComparison.OrdinalIgnoreCase) ||
             author.Contains("$(@%SystemRoot%", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(userId) &&
            (userId.Equals("NT AUTHORITY\\SYSTEM", StringComparison.OrdinalIgnoreCase) ||
             userId.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) ||
             userId.Equals("S-1-5-18", StringComparison.OrdinalIgnoreCase) ||
             userId.Equals("NT AUTHORITY\\LOCAL SERVICE", StringComparison.OrdinalIgnoreCase) ||
             userId.Equals("NT AUTHORITY\\NETWORK SERVICE", StringComparison.OrdinalIgnoreCase) ||
             userId.Contains("TrustedInstaller", StringComparison.OrdinalIgnoreCase)))
        {
            return taskPath.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    public string GetProtectionReason(string taskPath, string author, string userId)
    {
        if (taskPath.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase))
            return "Tarefa crítica do sistema operativo Windows (pasta \\Microsoft\\Windows).";
        if (!string.IsNullOrWhiteSpace(author) && author.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
            return "Tarefa oficial Microsoft com impacto potencial na estabilidade do sistema.";
        if (!string.IsNullOrWhiteSpace(userId) && userId.Contains("SYSTEM", StringComparison.OrdinalIgnoreCase))
            return "Tarefa executada sob a conta privilegiada NT AUTHORITY\\SYSTEM.";
        return "Tarefa protegida do sistema Windows.";
    }

    public bool TryRestartAsAdministrator(out string? error)
    {
        error = null;
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                exePath = Process.GetCurrentProcess().MainModule?.FileName;
            }

            if (string.IsNullOrWhiteSpace(exePath))
            {
                error = "Não foi possível determinar o caminho do executável atual.";
                return false;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            };

            Process.Start(startInfo);
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "Pedido de elevação UAC cancelado pelo utilizador.";
            return false;
        }
        catch (Exception ex)
        {
            error = $"Falha ao solicitar elevação UAC: {ex.Message}";
            return false;
        }
    }

    public string ExplainTaskResultCode(int resultCode)
    {
        uint code = unchecked((uint)resultCode);
        return code switch
        {
            0x00000000 => "Operação concluída com êxito",
            0x00000001 => "Função incorreta ou erro genérico no processo",
            0x00000002 => "Ficheiro não encontrado",
            0x00000003 => "Caminho não encontrado",
            0x00000005 => "Acesso negado",
            0x00041300 => "Tarefa pronta a ser executada",
            0x00041301 => "Tarefa atualmente em execução",
            0x00041302 => "Tarefa desativada",
            0x00041303 => "Tarefa ainda nunca foi executada",
            0x00041304 => "Não existem mais execuções agendadas",
            0x00041305 => "Uma ou mais propriedades não definidas",
            0x00041306 => "Última execução interrompida pelo utilizador",
            0x00041307 => "Sem acionadores ou acionadores desativados",
            0x00041308 => "Acionadores de evento sem horários definidos",
            0x0004131B => "Alguns acionadores podem não ser disparados",
            0x0004131C => "Sessão com opções incompatíveis",
            0x00041325 => "Agendador pediu à tarefa para ser executada",
            0x8004130F => "Credenciais não encontradas ou inválidas",
            0x8004131F => "Já existe uma instância desta tarefa em execução",
            0x80070002 => "Executável ou ficheiro especificado não encontrado",
            0x80070005 => "Acesso negado (privilégios insuficientes)",
            0x8007010B => "Diretório de trabalho inválido",
            0x800704DD => "Serviço indisponível ou utilizador não autenticado",
            0x800710E0 => "Pedido recusado pelo operador ou administrador",
            0xC000013A => "Aplicação terminada via CTRL+C ou encerramento forçado",
            0xFFFFFFFF => "Erro inesperado do processo (código -1)",
            _ when (code >= 0x00041300 && code <= 0x000413FF) => $"Estado informativo do Agendador (0x{code:X})",
            _ when (code >= 0x80000000) => $"Erro do sistema/Agendador (0x{code:X})",
            _ => $"Código de saída do processo: {resultCode} (0x{code:X})"
        };
    }

    public bool IsErrorResultCode(int resultCode)
    {
        uint code = unchecked((uint)resultCode);
        // Normal / benign scheduler codes
        if (code == 0x00000000) return false;
        if (code is 0x00041300 or 0x00041301 or 0x00041302 or 0x00041303 or 0x00041304 or 0x00041306 or 0x00041307 or 0x00041308 or 0x00041325)
            return false;
        return true;
    }
}
