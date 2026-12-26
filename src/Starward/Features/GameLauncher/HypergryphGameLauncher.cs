using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Starward.Features.GameLauncher;

/// <summary>
/// 针对鹰角游戏（如《明日方舟：终末地》）OneChannelLC.dll 父进程校验的启动桥接器：
/// 创建挂起状态的签名 Games.exe 作为父进程，再通过 PROC_THREAD_ATTRIBUTE_PARENT_PROCESS 拉起游戏进程。
/// </summary>
internal static class HypergryphGameLauncher
{
    public const string CliCommand = "launch-hypergryph";

    private static readonly string[] GameDirParentCandidates =
    [
        "PlatformProcess.exe",
        "QtWebEngineProcess.exe",
        "UnityCrashHandler64.exe",
    ];

    private const uint STARTF_USESHOWWINDOW = 0x0000_0001;
    private const ushort SW_HIDE = 0;
    private const ushort SW_SHOWNORMAL = 1;
    private const uint CREATE_SUSPENDED = 0x0000_0004;
    private const uint CREATE_NO_WINDOW = 0x0800_0000;
    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x0008_0000;
    private static readonly nint PROC_THREAD_ATTRIBUTE_PARENT_PROCESS = (nint)0x0002_0000;
    private const uint INFINITE = 0xFFFF_FFFF;
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x0000_2000;

    public sealed class LaunchSession : IDisposable
    {
        public int GameProcessId { get; }
        private nint _gameProcessHandle;
        private nint _parentProcessHandle;
        private nint _jobHandle;
        private readonly string? _tempDirToCleanup;
        private bool _disposed;

        internal LaunchSession(int gameProcessId, nint gameProcessHandle, nint parentProcessHandle, nint jobHandle, string? tempDirToCleanup)
        {
            GameProcessId = gameProcessId;
            _gameProcessHandle = gameProcessHandle;
            _parentProcessHandle = parentProcessHandle;
            _jobHandle = jobHandle;
            _tempDirToCleanup = tempDirToCleanup;
        }

        public void WaitForGameExitAndCleanup()
        {
            if (_disposed)
            {
                return;
            }
            try
            {
                if (_gameProcessHandle != nint.Zero)
                {
                    WaitForSingleObject(_gameProcessHandle, INFINITE);
                }
            }
            finally
            {
                Dispose();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            if (_parentProcessHandle != nint.Zero)
            {
                try
                {
                    TerminateProcess(_parentProcessHandle, 0);
                    WaitForSingleObject(_parentProcessHandle, 5000);
                }
                catch { }
                CloseHandle(_parentProcessHandle);
                _parentProcessHandle = nint.Zero;
            }

            if (_gameProcessHandle != nint.Zero)
            {
                CloseHandle(_gameProcessHandle);
                _gameProcessHandle = nint.Zero;
            }

            if (_jobHandle != nint.Zero)
            {
                CloseHandle(_jobHandle);
                _jobHandle = nint.Zero;
            }

            if (!string.IsNullOrWhiteSpace(_tempDirToCleanup))
            {
                try
                {
                    if (Directory.Exists(_tempDirToCleanup))
                    {
                        Directory.Delete(_tempDirToCleanup, true);
                    }
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// 补齐官方启动器默认传递的 -launcher_lang 与 -launcher_sub_channel 参数（避免与用户自定义参数重复）。
    /// </summary>
    public static string BuildLaunchArguments(string? existingArgs, int subChannel = 1)
    {
        string trimmed = existingArgs?.Trim() ?? string.Empty;
        var parts = new List<string>(3);

        if (!trimmed.Contains("-launcher_lang", StringComparison.OrdinalIgnoreCase))
        {
            string lang = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-cn" : "en-us";
            parts.Add($"-launcher_lang={lang}");
        }

        if (!trimmed.Contains("-launcher_sub_channel", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add($"-launcher_sub_channel={subChannel}");
        }

        if (!string.IsNullOrWhiteSpace(trimmed))
        {
            parts.Add(trimmed);
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// 以挂起状态的签名 Games.exe 作为父进程拉起目标游戏。
    /// 调用方需在需要提权时保证当前进程已处于管理员权限。
    /// </summary>
    public static LaunchSession Launch(string gameExePath, string arguments, string? overrideParentExePath = null)
    {
        if (string.IsNullOrWhiteSpace(gameExePath) || !File.Exists(gameExePath))
        {
            throw new FileNotFoundException("Game executable not found.", gameExePath);
        }

        (string parentExePath, string? tempDirToCleanup) = string.IsNullOrWhiteSpace(overrideParentExePath)
            ? ResolveParentExecutable(gameExePath)
            : (overrideParentExePath, null);

        string parentDir = Path.GetDirectoryName(parentExePath) ?? Path.GetTempPath();
        string gameDir = Path.GetDirectoryName(gameExePath) ?? Environment.CurrentDirectory;

        nint jobHandle = nint.Zero;
        nint parentProcessHandle = nint.Zero;
        nint gameProcessHandle = nint.Zero;
        nint attrList = nint.Zero;
        nint parentHandleBuffer = nint.Zero;
        bool attrListInitialized = false;

        try
        {
            jobHandle = CreateKillOnCloseJob();

            // 1. 创建挂起状态的 Games.exe 父进程（不执行任何代码，仅提供进程名与数字签名供 OneChannelLC 校验）
            var parentSi = new STARTUPINFOW
            {
                cb = Marshal.SizeOf<STARTUPINFOW>(),
                dwFlags = STARTF_USESHOWWINDOW,
                wShowWindow = SW_HIDE,
            };

            var parentCmd = new StringBuilder($"\"{parentExePath}\"");
            if (!CreateProcessW(
                parentExePath,
                parentCmd,
                nint.Zero,
                nint.Zero,
                false,
                CREATE_SUSPENDED | CREATE_NO_WINDOW,
                nint.Zero,
                parentDir,
                ref parentSi,
                out PROCESS_INFORMATION parentPi))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to create suspended parent process '{parentExePath}'.");
            }

            parentProcessHandle = parentPi.hProcess;
            CloseHandle(parentPi.hThread);

            if (jobHandle != nint.Zero)
            {
                AssignProcessToJobObject(jobHandle, parentProcessHandle);
            }

            // 2. 初始化 PROC_THREAD_ATTRIBUTE_PARENT_PROCESS 属性列表
            nuint attrListSize = 0;
            InitializeProcThreadAttributeList(nint.Zero, 1, 0, ref attrListSize);
            if (attrListSize == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to query PROC_THREAD_ATTRIBUTE_LIST size.");
            }

            attrList = Marshal.AllocHGlobal((nint)attrListSize);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrListSize))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to initialize PROC_THREAD_ATTRIBUTE_LIST.");
            }
            attrListInitialized = true;

            parentHandleBuffer = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(parentHandleBuffer, parentProcessHandle);

            if (!UpdateProcThreadAttribute(
                attrList,
                0,
                PROC_THREAD_ATTRIBUTE_PARENT_PROCESS,
                parentHandleBuffer,
                (nuint)IntPtr.Size,
                nint.Zero,
                nint.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to set PROC_THREAD_ATTRIBUTE_PARENT_PROCESS.");
            }

            // 3. 以 Games.exe 为父进程拉起游戏主程序
            var gameSi = new STARTUPINFOEXW
            {
                StartupInfo = new STARTUPINFOW
                {
                    cb = Marshal.SizeOf<STARTUPINFOEXW>(),
                    dwFlags = STARTF_USESHOWWINDOW,
                    wShowWindow = SW_SHOWNORMAL,
                },
                lpAttributeList = attrList,
            };

            var gameCmd = string.IsNullOrWhiteSpace(arguments)
                ? new StringBuilder($"\"{gameExePath}\"")
                : new StringBuilder($"\"{gameExePath}\" {arguments}");

            if (!CreateProcessWEx(
                gameExePath,
                gameCmd,
                nint.Zero,
                nint.Zero,
                false,
                EXTENDED_STARTUPINFO_PRESENT,
                nint.Zero,
                gameDir,
                ref gameSi,
                out PROCESS_INFORMATION gamePi))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to launch game process '{gameExePath}'.");
            }

            gameProcessHandle = gamePi.hProcess;
            CloseHandle(gamePi.hThread);

            var session = new LaunchSession(gamePi.dwProcessId, gameProcessHandle, parentProcessHandle, jobHandle, tempDirToCleanup);
            gameProcessHandle = nint.Zero;
            parentProcessHandle = nint.Zero;
            jobHandle = nint.Zero;
            tempDirToCleanup = null;
            return session;
        }
        finally
        {
            if (attrListInitialized)
            {
                DeleteProcThreadAttributeList(attrList);
            }
            if (attrList != nint.Zero)
            {
                Marshal.FreeHGlobal(attrList);
            }
            if (parentHandleBuffer != nint.Zero)
            {
                Marshal.FreeHGlobal(parentHandleBuffer);
            }
            if (gameProcessHandle != nint.Zero)
            {
                CloseHandle(gameProcessHandle);
            }
            if (parentProcessHandle != nint.Zero)
            {
                try { TerminateProcess(parentProcessHandle, 0); } catch { }
                CloseHandle(parentProcessHandle);
            }
            if (jobHandle != nint.Zero)
            {
                CloseHandle(jobHandle);
            }
            if (!string.IsNullOrWhiteSpace(tempDirToCleanup))
            {
                try
                {
                    if (Directory.Exists(tempDirToCleanup))
                    {
                        Directory.Delete(tempDirToCleanup, true);
                    }
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// 在非管理员主进程下通过提权后的 Starward.exe 子进程执行桥接启动。
    /// </summary>
    public static Process? StartElevatedHelper(string starwardExePath, string gameExePath, string arguments, out string errorFilePath)
    {
        errorFilePath = Path.Combine(Path.GetTempPath(), $"starward_hg_launch_{Guid.NewGuid():N}.err");
        string exeB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(gameExePath));
        string argsB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(arguments));
        string errB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(errorFilePath));
        string helperArgs = $"{CliCommand} --exe-b64 {exeB64} --args-b64 {argsB64} --err-b64 {errB64}";

        string? dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        bool needInjectDotnetRoot = !string.IsNullOrWhiteSpace(dotnetRoot)
            && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOTNET_ROOT", EnvironmentVariableTarget.User))
            && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOTNET_ROOT", EnvironmentVariableTarget.Machine));

        ProcessStartInfo psi;
        if (needInjectDotnetRoot)
        {
            psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c set \"DOTNET_ROOT={dotnetRoot}\" && set \"DOTNET_MULTILEVEL_LOOKUP=0\" && \"{starwardExePath}\" {helperArgs}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }
        else
        {
            psi = new ProcessStartInfo
            {
                FileName = starwardExePath,
                Arguments = helperArgs,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }

        return Process.Start(psi);
    }

    /// <summary>
    /// 提权子进程入口：执行父进程桥接启动并阻塞等待游戏退出后清理挂起父进程。
    /// </summary>
    public static int RunCliHelper(string[] args)
    {
        string? exePath = null;
        string gameArgs = string.Empty;
        string? errorFilePath = null;

        try
        {
            for (int i = 1; i < args.Length - 1; i++)
            {
                string key = args[i];
                string val = args[i + 1];
                if (key.Equals("--exe-b64", StringComparison.OrdinalIgnoreCase))
                {
                    exePath = Encoding.UTF8.GetString(Convert.FromBase64String(val));
                    i++;
                }
                else if (key.Equals("--args-b64", StringComparison.OrdinalIgnoreCase))
                {
                    gameArgs = Encoding.UTF8.GetString(Convert.FromBase64String(val));
                    i++;
                }
                else if (key.Equals("--err-b64", StringComparison.OrdinalIgnoreCase))
                {
                    errorFilePath = Encoding.UTF8.GetString(Convert.FromBase64String(val));
                    i++;
                }
            }

            if (string.IsNullOrWhiteSpace(exePath))
            {
                throw new ArgumentException("Missing --exe-b64 parameter.");
            }

            using var session = Launch(exePath, gameArgs);
            session.WaitForGameExitAndCleanup();
            return 0;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrWhiteSpace(errorFilePath))
            {
                try
                {
                    File.WriteAllText(errorFilePath, ex.Message, Encoding.UTF8);
                }
                catch { }
            }
            return 1;
        }
    }

    /// <summary>
    /// 解析合法签名的 Games.exe：
    /// 1. 优先使用本机已安装的鹰角官方启动器目录中的 Games.exe；
    /// 2. 回退将游戏目录内自带的鹰角签名可执行文件复制到临时目录并命名为 Games.exe。
    /// </summary>
    internal static (string ParentExePath, string? TempDirToCleanup) ResolveParentExecutable(string gameExePath)
    {
        // 1. 查找官方启动器已安装的 Games.exe
        foreach (string candidate in FindInstalledOfficialGamesExes())
        {
            if (File.Exists(candidate) && IsHypergryphSigned(candidate))
            {
                return (candidate, null);
            }
        }

        // 2. 回退：从游戏目录选取发行商签名的 exe，复制到临时目录命名为 Games.exe
        string? gameDir = Path.GetDirectoryName(gameExePath);
        string? sourceExe = null;
        if (!string.IsNullOrWhiteSpace(gameDir))
        {
            var candidates = GameDirParentCandidates
                .Select(name => Path.Combine(gameDir, name))
                .Append(gameExePath)
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            sourceExe = candidates.FirstOrDefault(IsHypergryphSigned) ?? candidates.FirstOrDefault();
        }

        sourceExe ??= gameExePath;
        return StageTemporaryGamesExe(sourceExe);
    }

    private static (string ParentExePath, string? TempDirToCleanup) StageTemporaryGamesExe(string sourceExePath)
    {
        string sharedDir = Path.Combine(Path.GetTempPath(), "Starward", "HypergryphParent");
        Directory.CreateDirectory(sharedDir);
        string sharedTarget = Path.Combine(sharedDir, "Games.exe");

        try
        {
            var srcInfo = new FileInfo(sourceExePath);
            if (!File.Exists(sharedTarget))
            {
                File.Copy(sourceExePath, sharedTarget, true);
                File.SetLastWriteTimeUtc(sharedTarget, srcInfo.LastWriteTimeUtc);
            }
            else
            {
                var dstInfo = new FileInfo(sharedTarget);
                if (dstInfo.Length != srcInfo.Length || dstInfo.LastWriteTimeUtc != srcInfo.LastWriteTimeUtc)
                {
                    File.Copy(sourceExePath, sharedTarget, true);
                    File.SetLastWriteTimeUtc(sharedTarget, srcInfo.LastWriteTimeUtc);
                }
            }
            return (sharedTarget, null);
        }
        catch (IOException)
        {
            // 共享目录中的 Games.exe 正被其他实例占用，改用独立临时目录
            string uniqueDir = Path.Combine(sharedDir, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(uniqueDir);
            string uniqueTarget = Path.Combine(uniqueDir, "Games.exe");
            File.Copy(sourceExePath, uniqueTarget, true);
            return (uniqueTarget, uniqueDir);
        }
    }

    private static List<string> FindInstalledOfficialGamesExes()
    {
        var roots = new List<string>();
        void AddRoot(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }
            string dir = path.Trim().Trim('"');
            if (dir.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) && !roots.Contains(dir, StringComparer.OrdinalIgnoreCase))
            {
                roots.Add(dir);
            }
        }

        try
        {
            foreach (string subName in Registry.ClassesRoot.GetSubKeyNames())
            {
                if (!subName.StartsWith("hypergryphlauncher", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                using var cmdKey = Registry.ClassesRoot.OpenSubKey($@"{subName}\shell\open\command");
                if (cmdKey?.GetValue(null) is string cmd && !string.IsNullOrWhiteSpace(cmd))
                {
                    AddRoot(ExtractExeFromCommand(cmd));
                }
            }
        }
        catch { }

        const string uninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var uninstallKey = baseKey.OpenSubKey(uninstallPath);
                    if (uninstallKey is null)
                    {
                        continue;
                    }
                    foreach (string name in uninstallKey.GetSubKeyNames())
                    {
                        using var appKey = uninstallKey.OpenSubKey(name);
                        string? displayName = appKey?.GetValue("DisplayName") as string;
                        if (string.Equals(displayName, "鹰角启动器", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(displayName, "Hypergryph Launcher", StringComparison.OrdinalIgnoreCase))
                        {
                            AddRoot(appKey?.GetValue("InstallLocation") as string);
                            AddRoot(ExtractExeFromCommand(appKey?.GetValue("DisplayIcon") as string));
                        }
                    }
                }
                catch { }
            }
        }

        foreach (string envVar in new[] { "ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA" })
        {
            string? baseDir = Environment.GetEnvironmentVariable(envVar);
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                AddRoot(Path.Combine(baseDir, "Hypergryph Launcher"));
            }
        }

        var candidates = new List<(Version Version, string Path)>();
        foreach (string root in roots)
        {
            string direct = Path.Combine(root, "Games.exe");
            if (File.Exists(direct))
            {
                candidates.Add((new Version(0, 0), direct));
            }
            try
            {
                foreach (string subDir in Directory.EnumerateDirectories(root))
                {
                    string folderName = Path.GetFileName(subDir);
                    if (Version.TryParse(folderName, out Version? ver))
                    {
                        string versioned = Path.Combine(subDir, "Games.exe");
                        if (File.Exists(versioned))
                        {
                            candidates.Add((ver, versioned));
                        }
                    }
                }
            }
            catch { }
        }

        return candidates
            .OrderByDescending(x => x.Version)
            .Select(x => x.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? ExtractExeFromCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }
        string trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            int end = trimmed.IndexOf('"', 1);
            if (end > 1)
            {
                return trimmed[1..end];
            }
        }
        int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            return trimmed[..(exeIdx + 4)];
        }
        return trimmed;
    }

    private static bool IsHypergryphSigned(string exePath)
    {
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = X509Certificate.CreateFromSignedFile(exePath);
#pragma warning restore SYSLIB0057
            string subject = cert.Subject ?? string.Empty;
            return subject.Contains("Hypergryph", StringComparison.OrdinalIgnoreCase)
                || subject.Contains("Gryph", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static nint CreateKillOnCloseJob()
    {
        nint job = CreateJobObjectW(nint.Zero, null);
        if (job == nint.Zero)
        {
            return nint.Zero;
        }
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
            },
        };
        int length = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        nint ptr = Marshal.AllocHGlobal(length);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ptr, (uint)length))
            {
                CloseHandle(job);
                return nint.Zero;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        return job;
    }

    #region Win32 P/Invoke

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOW
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public uint dwX;
        public uint dwY;
        public uint dwXSize;
        public uint dwYSize;
        public uint dwXCountChars;
        public uint dwYCountChars;
        public uint dwFillAttribute;
        public uint dwFlags;
        public ushort wShowWindow;
        public ushort cbReserved2;
        public nint lpReserved2;
        public nint hStdInput;
        public nint hStdOutput;
        public nint hStdError;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOEXW
    {
        public STARTUPINFOW StartupInfo;
        public nint lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public nint hProcess;
        public nint hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        StringBuilder? lpCommandLine,
        nint lpProcessAttributes,
        nint lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        nint lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOW lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessWEx(
        string? lpApplicationName,
        StringBuilder? lpCommandLine,
        nint lpProcessAttributes,
        nint lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        nint lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOEXW lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(
        nint lpAttributeList,
        uint dwAttributeCount,
        uint dwFlags,
        ref nuint lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(
        nint lpAttributeList,
        uint dwFlags,
        nint Attribute,
        nint lpValue,
        nuint cbSize,
        nint lpPreviousValue,
        nint lpReturnSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void DeleteProcThreadAttributeList(nint lpAttributeList);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateJobObjectW(nint lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(
        nint hJob,
        int JobObjectInformationClass,
        nint lpJobObjectInformation,
        uint cbJobObjectInformationLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(nint hJob, nint hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(nint hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint hObject);

    #endregion
}
