// Modified by zSilverSkyz on 2026-12-30. Based on SecHex-Spoofy by SecHex. Licensed under GPL v2.
using Microsoft.Win32;
using Siticone.Desktop.UI.WinForms;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Net;
using System.ServiceProcess;

namespace SecHex_GUI
{

    public partial class south_africa : MetroFramework.Forms.MetroForm
    {
        private System.Windows.Forms.Timer timer;
        private float animationProgress = 0.0f;
        private int steps = 200;
        private Color startColor = Color.FromArgb(23, 23, 23);
        private Color middleColor = Color.FromArgb(248, 248, 248);
        private Color endColor = Color.FromArgb(23, 23, 23);
        private Color currentColor;
        private bool isDragging;
        private Point offset;
        private bool isAnimationRunning = false;
        private Color previousColor;

        public south_africa()
        {
            InitializeComponent();
            SetStyle(ControlStyles.DoubleBuffer | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
            UpdateStyles();

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 340;


            this.DoubleBuffered = true;
            timer.Start();

            previousColor = currentColor;
        }


        // Functions 
        private void FlushDnsCache()
        {
            try
            {
                var (exitCode, output) = CommandLine.Run("ipconfig", "/flushdns");
                MessageBox.Show(exitCode == 0 ? "DNS-Cache cleared." : "DNS-Cache could not be cleared:\n" + output.Trim());
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }


        private void ClearWindowsLogs()
        {
            try
            {
                Directory.CreateDirectory(BackupFolder);
                var results = new List<string>();
                foreach (string log in new[] { "Application", "System", "Setup" })
                {
                    // /bu saves the log before clearing it; if saving fails, the log is not cleared.
                    string savedLog = Path.Combine(BackupFolder, $"{log}_{Timestamp()}.evtx");
                    var (exitCode, output) = CommandLine.Run("wevtutil", "cl", log, "/bu:" + savedLog);
                    results.Add(exitCode == 0 ? $"{log}: cleared" : $"{log}: not cleared ({output.Trim()})");
                }

                MessageBox.Show(string.Join(Environment.NewLine, results) + $"\n\nCopies of the cleared logs are in:\n{BackupFolder}");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        private void ClearTemporaryCache()
        {
            CleanOldFiles("Temporary files", Path.GetTempPath());
        }

        private void ClearWindowsTempLol()
        {
            CleanOldFiles("Windows Temp folder", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));
        }

        private static void CleanOldFiles(string label, string folder)
        {
            try
            {
                var (deleted, kept) = OldFileCleaner.DeleteOlderThan(folder, TimeSpan.FromDays(7));
                MessageBox.Show($"{label}: {deleted} old items deleted, {kept} kept (used in the last 7 days, or in use).");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        private static string BackupFolder => Path.Combine(AppContext.BaseDirectory, "Backup");

        private static string Timestamp() => DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");

        // An IP reset removes manual addresses, gateways and DNS servers, so save them first.
        private static string SaveNetworkSettings()
        {
            string? script = NetworkUndoScript.Build();
            if (script == null)
                return "Your adapters use automatic settings, so there is nothing to put back.";

            Directory.CreateDirectory(BackupFolder);
            string path = Path.Combine(BackupFolder, $"undo-network-reset_{Timestamp()}.cmd");
            File.WriteAllText(path, script);
            return $"To put back your manual network settings, run as administrator:\n{path}";
        }

        private void TcpRst()
        {
            try
            {
                string undoInfo = SaveNetworkSettings();
                var (exitCode, output) = CommandLine.Run("netsh", "int", "ip", "reset");

                // Windows always refuses to reset one protected entry, which makes netsh report failure even when the rest worked.
                bool worked = exitCode == 0 || output.Split("OK!").Length > 10;
                MessageBox.Show(worked
                    ? $"TCP/IP reset done. Restart your PC to finish.\n\n{undoInfo}"
                    : $"TCP/IP reset failed:\n{output.Trim()}");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        private void CookieRst()
        {
            DeleteCookies("Chrome", BrowserCookies.Chrome(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
        }

        private static void DeleteCookies(string browser, IReadOnlyCollection<string> cookieFiles)
        {
            if (cookieFiles.Count == 0)
            {
                MessageBox.Show($"{browser} cookies not found.");
                return;
            }

            int deleted = 0;
            foreach (string file in cookieFiles)
            {
                try
                {
                    File.Delete(file);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            MessageBox.Show(deleted == cookieFiles.Count
                ? $"{browser} cookies cleared."
                : $"{browser} cookies: {deleted} of {cookieFiles.Count} files deleted. Close {browser} completely and try again.");
        }

        private void FirefoxCookieReset()
        {
            DeleteCookies("Firefox", BrowserCookies.Firefox(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
        }

        // THANKS TO Starcharms -> github.com/starcharms
        private void rstreset()
        {
            try
            {
                string undoInfo = SaveNetworkSettings();

                RunCommand("reg", "add \"HKLM\\System\\CurrentControlSet\\Services\\BFE\" /v \"Start\" /t REG_DWORD /d \"2\" /f");
                RunCommand("reg", "add \"HKLM\\System\\CurrentControlSet\\Services\\Dnscache\" /v \"Start\" /t REG_DWORD /d \"2\" /f");
                RunCommand("reg", "add \"HKLM\\System\\CurrentControlSet\\Services\\MpsSvc\" /v \"Start\" /t REG_DWORD /d \"2\" /f");
                RunCommand("reg", "add \"HKLM\\System\\CurrentControlSet\\Services\\WinHttpAutoProxySvc\" /v \"Start\" /t REG_DWORD /d \"3\" /f");
                RunCommand("sc", "config Dhcp start= auto");
                RunCommand("sc", "config DPS start= auto");
                RunCommand("sc", "config lmhosts start= auto");
                RunCommand("sc", "config NlaSvc start= auto");
                RunCommand("sc", "config nsi start= auto");
                RunCommand("sc", "config RmSvc start= auto");
                RunCommand("sc", "config Wcmsvc start= auto");
                RunCommand("sc", "config WdiServiceHost start= demand");
                RunCommand("sc", "config Winmgmt start= auto");
                RunCommand("sc", "config NcbService start= demand");
                RunCommand("sc", "config Netman start= demand");
                RunCommand("sc", "config netprofm start= demand");
                RunCommand("sc", "config WlanSvc start= auto");
                RunCommand("sc", "config WwanSvc start= demand");
                RunCommand("net", "start Dhcp");
                RunCommand("net", "start DPS");
                RunCommand("net", "start NlaSvc");
                RunCommand("net", "start nsi");
                RunCommand("net", "start RmSvc");
                RunCommand("net", "start Wcmsvc");

                RestartActiveNetworkAdapters();

                RunCommand("arp", "-d *");
                RunCommand("route", "-f");
                RunCommand("nbtstat", "-R");
                RunCommand("nbtstat", "-RR");
                RunCommand("netsh", "winsock reset");
                RunCommand("netsh", "int 6to4 reset all");
                RunCommand("netsh", "int httpstunnel reset all");
                RunCommand("netsh", "int ip reset");
                RunCommand("netsh", "int isatap reset all");
                RunCommand("netsh", "int tcp reset all");
                RunCommand("netsh", "int teredo reset all");
                RunCommand("ipconfig", "/release");
                RunCommand("ipconfig", "/flushdns");
                RunCommand("ipconfig", "/flushdns");
                RunCommand("ipconfig", "/flushdns");
                RunCommand("ipconfig", "/renew");

                MessageBox.Show($"Connection reset done. Restart your PC to finish.\n\n{undoInfo}");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        // THANKS TO Starcharms -> github.com/starcharms

        private void Fortnite()
        {
            try
            {
                KillProcess("epicgameslauncher.exe");
                KillProcess("FortniteClient-Win64-Shipping_EAC.exe");
                KillProcess("FortniteClient-Win64-Shipping.exe");
                KillProcess("FortniteClient-Win64-Shipping_BE.exe");
                KillProcess("FortniteLauncher.exe");
                KillProcess("EpicGamesLauncher.exe");
                KillProcess("FortniteClient-Win64-Shipping.exe");
                KillProcess("EpicGamesLauncher.exe");
                KillProcess("EasyAntiCheat_Setup.exe");
                KillProcess("FortniteLauncher.exe");
                KillProcess("EpicWebHelper.exe");
                KillProcess("FortniteClient-Win64-Shipping.exe");
                KillProcess("EasyAntiCheat.exe");
                KillProcess("BEService_x64.exe");
                KillProcess("EpicGamesLauncher.exe");
                KillProcess("FortniteClient-Win64-Shipping_BE.exe");
                KillProcess("FortniteClient-Win64-Shipping_EAC.exe");
                KillProcess("EasyAntiCheat.exe");
                KillProcess("dnf.exe");
                KillProcess("DNF.exe");
                KillProcess("BattleEye.exe");
                KillProcess("BEService.exe");
                KillProcess("BEServices.exe");
                StopService("BEService");
                StopService("EasyAntiCheat");

                MessageBox.Show("Fortnite ANTI Cheat successfully terminated.");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        // THANKS TO Starcharms -> github.com/starcharms

        private void FiveM()
        {
            try
            {
                KillProcess("FiveM.exe");
                KillProcess("FiveM_b2802_DumpServer.exe");
                KillProcess("FiveM_b2802_GTAProcess.exe");
                KillProcess("FiveM_ChromeBrowser.exe");
                KillProcess("FiveM_ROSLauncher.exe");
                KillProcess("FiveM_FiveM_ROSService.exe");
                KillProcess("Steam.exe");
                KillProcess("steam.exe");
                KillProcess("EpicGamesLauncher.exe");
                KillProcess("EpicGamesLauncher.exe");
                KillProcess("EpicWebHelper.exe");
                KillProcess("EpicGamesLauncher.exe");
                KillProcess("smartscreen.exe");
                KillProcess("dnf.exe");
                KillProcess("DNF.exe");
                KillProcess("CrossProxy.exe");
                KillProcess("tensafe_1.exe");
                KillProcess("TenSafe_1.exe");
                KillProcess("tensafe_2.exe");
                KillProcess("tencentdl.exe");
                KillProcess("TenioDL.exe");
                KillProcess("uishell.exe");
                KillProcess("BackgroundDownloader.exe");
                KillProcess("conime.exe");
                KillProcess("QQDL.EXE");
                KillProcess("qqlogin.exe");
                KillProcess("dnfchina.exe");
                KillProcess("dnfchinatest.exe");
                KillProcess("dnf.exe");
                KillProcess("txplatform.exe");
                KillProcess("TXPlatform.exe");
                KillProcess("Launcher.exe");
                KillProcess("LauncherPatcher.exe");
                KillProcess("SocialClubHelper.exe");
                KillProcess("RockstarErrorHandler.exe");
                KillProcess("RockstarService.exe");
                StopService("Steam");
                StopService("Rockstar Games");
                StopService("FiveM");

                MessageBox.Show("FiveM ANTI Cheat successfully terminated.");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        private void Valoranto()
        {
            try
            {
                KillProcess("EasyAntiCheat_Setup.exe");
                KillProcess("EasyAntiCheat.exe");
                KillProcess("BEService_x64.exe");
                KillProcess("smartscreen.exe");
                KillProcess("EasyAntiCheat.exe");
                KillProcess("dnf.exe");
                KillProcess("DNF.exe");
                KillProcess("CrossProxy.exe");
                KillProcess("tensafe_1.exe");
                KillProcess("TenSafe_1.exe");
                KillProcess("tensafe_2.exe");
                KillProcess("tencentdl.exe");
                KillProcess("TenioDL.exe");
                KillProcess("uishell.exe");
                KillProcess("BackgroundDownloader.exe");
                KillProcess("conime.exe");
                KillProcess("QQDL.EXE");
                KillProcess("qqlogin.exe");
                KillProcess("dnfchina.exe");
                KillProcess("dnfchinatest.exe");
                KillProcess("dnf.exe");
                KillProcess("txplatform.exe");
                KillProcess("TXPlatform.exe");
                KillProcess("Launcher.exe");
                KillProcess("LauncherPatcher.exe");
                KillProcess("OriginWebHelperService.exe");
                KillProcess("Origin.exe");
                KillProcess("OriginClientService.exe");
                KillProcess("OriginER.exe");
                KillProcess("OriginThinSetupInternal.exe");
                KillProcess("OriginLegacyCLI.exe");
                KillProcess("Agent.exe");
                KillProcess("Client.exe");
                KillProcess("BattleEye.exe");
                KillProcess("BEService.exe");
                KillProcess("BEServices.exe");
                StopService("BEService");
                StopService("EasyAntiCheat");
                StopService("PunkBuster");
                StopService("Vanguard");
                StopService("ricocheat");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
            finally
            {
                MessageBox.Show("Valorant ANTI Cheat successfully terminated.");
            }
        }


        // THANKS TO Starcharms -> github.com/starcharms


        // Currently updating...
        private int directoriesDeleted = 0;
        private void CleanAnticheatTraces()
        {
            try
            {
                // Caches, logs and crash reports only: not the installed program, game settings or saves.
                string battleNet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Battle.net");
                foreach (string cache in new[] { "BrowserCache", "Cache", "CachedData", "Logs", "WidevineCdm" })
                    DeleteDirectory(Path.Combine(battleNet, cache));
                DeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Call of Duty Black Ops Cold War", "report"));

                DeleteRegistryKey("SOFTWARE\\WOW6432Node\\EasyAntiCheat");
                DeleteRegistryKey("SYSTEM\\ControlSet001\\Services\\EasyAntiCheat");
                DeleteRegistryKey("SYSTEM\\ControlSet001\\Services\\EasyAntiCheat\\Security");
                DeleteRegistryKey("SOFTWARE\\WOW6432Node\\EasyAntiCheat");
                DeleteRegistryKey("SYSTEM\\ControlSet001\\Services\\EasyAntiCheat");
                DeleteRegistryKey("SOFTWARE\\WOW6432Node\\EasyAntiCheat");

                MessageBox.Show("Battle.net caches and logs, and the EasyAntiCheat registry entries, were deleted.");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error cleaning Anti-Cheat traces: " + ex.Message);
            }
        }

        // THANKS TO Starcharms -> github.com/starcharms
        private void UnlinkXbox()
        {
            try
            {
                // XboxGipSvc is left alone: it runs Xbox controllers and accessories.
                string[] services = { "XblAuthManager", "XblGameSave", "XboxNetApiSvc" };
                string[] tasks = { "Microsoft\\XblGameSave\\XblGameSaveTask" };
                string[] domains = { "xboxlive.com", "user.auth.xboxlive.com", "presence-heartbeat.xboxlive.com" };

                var startTypes = new Dictionary<string, string>();
                foreach (ServiceController service in ServiceController.GetServices().Where(s => services.Contains(s.ServiceName)))
                {
                    // Already disabled means an earlier run did it, so the undo script goes back to the Windows default.
                    startTypes[service.ServiceName] = service.StartType == ServiceStartMode.Automatic ? "auto" : "demand";
                }

                // Write the undo script before changing anything.
                Directory.CreateDirectory(BackupFolder);
                string undoPath = Path.Combine(BackupFolder, $"undo-unlink-xbox_{Timestamp()}.cmd");
                File.WriteAllText(undoPath, XboxUndoScript.Build(startTypes, tasks, HostsFile.SystemPath));

                var failed = new List<string>();
                foreach (string service in startTypes.Keys)
                {
                    CommandLine.Run("sc", "stop", service);
                    if (CommandLine.Run("sc", "config", service, "start=", "disabled").ExitCode != 0)
                        failed.Add(service);
                }
                foreach (string task in tasks)
                {
                    if (CommandLine.Run("schtasks", "/Change", "/TN", task, "/disable").ExitCode != 0)
                        failed.Add(task);
                }
                HostsFile.Block(HostsFile.SystemPath, domains);

                string result = failed.Count == 0 ? "Xbox unlinked." : "Xbox partly unlinked. Could not disable: " + string.Join(", ", failed);
                MessageBox.Show($"{result}\n\nTo undo this, run as administrator:\n{undoPath}");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        private void UnlinkDiscord()
        {
            try
            {
                // Renames Discord's game-activity module, in every installed version. Reinstalling Discord brings it back.
                int renamed = 0;
                foreach (string module in DiscordModules.Find(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
                {
                    // Discord can reinstall the module, so an earlier renamed copy may already be there.
                    string target = Path.Combine(Path.GetDirectoryName(module)!, "SecHex_Was_Here");
                    Directory.Move(module, Directory.Exists(target) ? $"{target}_{Timestamp()}" : target);
                    renamed++;
                }
                MessageBox.Show(renamed > 0 ? "Discord unlinked." : "Discord's game-activity module was not found, so nothing was changed.");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Discord could not be unlinked. Close Discord completely and try again.\n\n" + ex.Message);
            }
        }

        // THANKS TO Starcharms -> github.com/starcharms




        // Only restarts adapters that are in use, so adapters you disabled on purpose stay disabled.
        static void RestartActiveNetworkAdapters()
        {
            CommandLine.Run("powershell.exe", "-NoProfile", "-Command",
                "Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | Restart-NetAdapter -Confirm:$false");
        }

        static void RunCommand(string command, string arguments)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo(command);
            startInfo.Arguments = arguments;
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;

            Process process = new Process();
            process.StartInfo = startInfo;
            process.Start();

            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();

            process.WaitForExit();
        }


        // Kill a specifg Windows Task
        static void KillProcess(string processName)
        {
            Process[] processes = Process.GetProcessesByName(processName);
            foreach (Process process in processes)
            {
                process.Kill();
            }
        }
        static void StopService(string serviceName)
        {
            ServiceController service = new ServiceController(serviceName);
            if (service.Status == ServiceControllerStatus.Running)
            {
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped);
            }
        }

        private void DeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                    directoriesDeleted++;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error deleting directory '{path}': {ex.Message}");
            }
        }

        private void DeleteRegistryKey(string keyPath)
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(keyPath, true))
            {
                if (key != null)
                {
                    foreach (string subKeyName in key.GetSubKeyNames())
                    {
                        key.DeleteSubKeyTree(subKeyName);
                    }
                    Registry.LocalMachine.DeleteSubKey(keyPath, false);
                }
            }
        }

        private void ShowNotification(string message, NotificationType type)
        {
            MessageBox.Show(message, "SecHex v2.0", MessageBoxButtons.OK, GetNotificationIcon(type));
        }
        private MessageBoxIcon GetNotificationIcon(NotificationType type)
        {
            switch (type)
            {
                case NotificationType.Success:
                    return MessageBoxIcon.Information;
                case NotificationType.Error:
                    return MessageBoxIcon.Error;
                case NotificationType.Warning:
                    return MessageBoxIcon.Warning;
                default:
                    return MessageBoxIcon.None;
            }
        }

        private enum NotificationType
        {
            Success,
            Error,
            Warning
        }


        // Cleaning Functions
        private bool isTempClearCheckboxChecked = false;
        private bool isWinLogCheckboxChecked = false;
        private bool isDnsCheckboxChecked = false;
        private bool isWinTempCheckboxChecked = false;
        private bool isTcpCheckboxChecked = false;
        private bool isCookieCheckboxChecked = false;
        private bool isDocsCheckboxChecked = false;
        private bool isrstconnectCheckBoxChecked = false;
        private bool isFirefoxCookieResetChecked = false;


        // Anti Cheat Terminator 
        private bool isfortniteChecked = false;
        private bool isfivemChecked = false;
        private bool isValorantChecked = false;
        private bool isAntiCheatTracerChecked = false;


        //Unlink Functions
        private bool isXboxChecked = false;
        private bool isDiscordChecked = false;

        private void dnsflush_CheckedChanged(object sender, EventArgs e)
        {
            isDnsCheckboxChecked = dnsflush.Checked;
        }

        private void tcpp_CheckedChanged(object sender, EventArgs e)
        {
            isTcpCheckboxChecked = tcpp.Checked;
        }

        private void wifireset_CheckedChanged(object sender, EventArgs e)
        {
            isrstconnectCheckBoxChecked = wifireset.Checked;
        }

        private void windowslogs_CheckedChanged(object sender, EventArgs e)
        {
            isWinLogCheckboxChecked = windowslogs.Checked;

        }

        private void tempfi_CheckedChanged(object sender, EventArgs e)
        {
            isTempClearCheckboxChecked = tempfi.Checked;
        }

        private void wintempp_CheckedChanged(object sender, EventArgs e)
        {
            isWinTempCheckboxChecked = wintempp.Checked;
        }

        private void chromecookies_CheckedChanged(object sender, EventArgs e)
        {
            isCookieCheckboxChecked = chromecookies.Checked;
        }

        private void firefoxcookies_CheckedChanged(object sender, EventArgs e)
        {
            isFirefoxCookieResetChecked = firefoxcookies.Checked;
        }


        // Anti Cheat Terminator

        private void fortnite_CheckedChanged(object sender, EventArgs e)
        {
            isfortniteChecked = fortnite.Checked;
        }

        private void fivemm_CheckedChanged(object sender, EventArgs e)
        {
            isfivemChecked = fivemm.Checked;
        }

        private void valorant_CheckedChanged(object sender, EventArgs e)
        {
            isValorantChecked = valorant.Checked;
        }
        private void antishittracer_CheckedChanged(object sender, EventArgs e)
        {
            isAntiCheatTracerChecked = antishittracer.Checked;
        }


        // Unlink Functions

        private void unlinkxbox_CheckedChanged(object sender, EventArgs e)
        {
            isXboxChecked = unlinkxbox.Checked;
        }
        private void unlinkdc_CheckedChanged(object sender, EventArgs e)
        {
            isDiscordChecked = unlinkdc.Checked;
        }


        private void spoofall_Click(object sender, EventArgs e)
        {
            if (isDnsCheckboxChecked)
            {
                FlushDnsCache();
            }

            if (isWinLogCheckboxChecked)
            {
                ClearWindowsLogs();
            }

            if (isTempClearCheckboxChecked)
            {
                ClearTemporaryCache();
            }

            if (isWinTempCheckboxChecked)
            {
                ClearWindowsTempLol();
            }

            if (isTcpCheckboxChecked)
            {
                TcpRst();
            }

            if (isCookieCheckboxChecked)
            {
                CookieRst();
            }

            if (isrstconnectCheckBoxChecked)
            {
                rstreset();
            }

            if (isFirefoxCookieResetChecked)
            {
                FirefoxCookieReset();
            }

            if (isfortniteChecked)
            {
                Fortnite();
            }

            if (isfivemChecked)
            {
                FiveM();
            }

            if (isValorantChecked)
            {
                Valoranto();
            }

            if (isAntiCheatTracerChecked)
            {
                CleanAnticheatTraces();
            }

            if (isXboxChecked)
            {
                UnlinkXbox();
            }

            if (isDiscordChecked)
            {
                UnlinkDiscord();
            }

        }

        private void south_africa_Load(object sender, EventArgs e)
        {

        }

    }
}
