// Added by zSilverSkyz on 2026-12-30 to a modified version of SecHex-Spoofy by SecHex. Licensed under GPL v2.
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Win32;

namespace SecHex_GUI
{
    /// <summary>
    /// Writes a .reg file that puts back exactly the values this program changes.
    /// Values that do not exist yet are written as deletions, so importing the file removes them again.
    /// </summary>
    internal static class RegistryBackup
    {
        private const string NetworkClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        private const string TcpipParameters = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters";
        private const string IdeDevices = @"SYSTEM\CurrentControlSet\Enum\IDE";

        public static string Create(string folder)
        {
            Directory.CreateDirectory(folder);

            var reg = new StringBuilder();
            reg.Append("Windows Registry Editor Version 5.00\r\n\r\n");
            reg.Append("; Values under HKEY_LOCAL_MACHINE\\HARDWARE are not included: Windows rebuilds them at every start.\r\n\r\n");

            RegistryKey lm = Registry.LocalMachine;
            AppendValues(reg, lm, @"SOFTWARE\Microsoft\Cryptography", "MachineGuid");
            AppendValues(reg, lm, @"SOFTWARE\Microsoft\SQMClient", "MachineId");
            AppendValues(reg, lm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductId");
            AppendValues(reg, lm, @"SYSTEM\CurrentControlSet\Control\IDConfigDB\Hardware Profiles\0001", "HwProfileGuid");
            AppendValues(reg, lm, @"SYSTEM\CurrentControlSet\Control\SystemInformation", "BIOSReleaseDate");

            string[] nameValues = { "ComputerName", "ActiveComputerName", "ComputerNamePhysicalDnsDomain" };
            AppendValues(reg, lm, @"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName", nameValues);
            AppendValues(reg, lm, @"SYSTEM\CurrentControlSet\Control\ComputerName\ActiveComputerName", nameValues);

            AppendValues(reg, lm, TcpipParameters, "Hostname", "NV Hostname");
            foreach (string name in SubKeyNames(lm, TcpipParameters + @"\Interfaces"))
                AppendValues(reg, lm, $@"{TcpipParameters}\Interfaces\{name}", "Hostname", "NV Hostname");

            // Adapters are the four-digit subkeys; "Properties" and "Configuration" are not adapters.
            foreach (string name in SubKeyNames(lm, NetworkClass))
                if (name.Length == 4 && name.All(char.IsDigit))
                    AppendValues(reg, lm, $@"{NetworkClass}\{name}", "NetworkAddress");

            foreach (string controller in SubKeyNames(lm, IdeDevices))
                foreach (string disk in SubKeyNames(lm, $@"{IdeDevices}\{controller}"))
                    AppendValues(reg, lm, $@"{IdeDevices}\{controller}\{disk}", "SerialNumber");

            string path = Path.Combine(folder, $"registry-undo_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.reg");
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, Encoding.Unicode))
                writer.Write(reg.ToString());
            return path;
        }

        internal static void AppendValues(StringBuilder reg, RegistryKey hive, string keyPath, params string[] valueNames)
        {
            using RegistryKey? key = hive.OpenSubKey(keyPath);
            if (key == null)
                return;

            reg.Append('[').Append(hive.Name).Append('\\').Append(keyPath).Append("]\r\n");
            foreach (string valueName in valueNames)
            {
                reg.Append('"').Append(Escape(valueName)).Append("\"=");
                object? value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                reg.Append(value == null ? "-" : Format(value, key.GetValueKind(valueName))).Append("\r\n");
            }
            reg.Append("\r\n");
        }

        private static string[] SubKeyNames(RegistryKey hive, string keyPath)
        {
            using RegistryKey? key = hive.OpenSubKey(keyPath);
            return key?.GetSubKeyNames() ?? Array.Empty<string>();
        }

        private static string Format(object value, RegistryValueKind kind)
        {
            switch (kind)
            {
                case RegistryValueKind.String:
                    string text = (string)value;
                    return text.Any(char.IsControl) ? "hex(1):" + Hex(ZeroTerminated(text)) : $"\"{Escape(text)}\"";
                case RegistryValueKind.ExpandString:
                    return "hex(2):" + Hex(ZeroTerminated((string)value));
                case RegistryValueKind.MultiString:
                    return "hex(7):" + Hex(Encoding.Unicode.GetBytes(string.Concat(((string[])value).Select(s => s + "\0")) + "\0"));
                case RegistryValueKind.DWord:
                    return "dword:" + ((int)value).ToString("x8", CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord:
                    return "hex(b):" + Hex(BitConverter.GetBytes((long)value));
                case RegistryValueKind.Binary:
                    return "hex:" + Hex((byte[])value);
                default:
                    throw new NotSupportedException($"Cannot back up a registry value of type {kind}.");
            }
        }

        private static byte[] ZeroTerminated(string text) => Encoding.Unicode.GetBytes(text + "\0");

        private static string Hex(byte[] bytes) => string.Join(",", bytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

        private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    /// <summary>Deletes only items nobody has touched for a while, and carries on past files that are in use.</summary>
    internal static class OldFileCleaner
    {
        public static (int Deleted, int Kept) DeleteOlderThan(string folder, TimeSpan age)
        {
            int deleted = 0, kept = 0;
            DateTime threshold = DateTime.Now - age;

            foreach (FileSystemInfo item in new DirectoryInfo(folder).EnumerateFileSystemInfos().ToList())
            {
                try
                {
                    if (NewestActivity(item) >= threshold)
                    {
                        kept++;
                        continue;
                    }

                    Delete(item);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    kept++;
                }
            }

            return (deleted, kept);
        }

        // Links are removed as links; what they point to is left alone.
        // Directory.Delete(recursive: true) is avoided because .NET 6 can fail on folders that contain a junction.
        private static void Delete(FileSystemInfo item)
        {
            if (item is DirectoryInfo directory && !IsLink(directory))
            {
                foreach (FileSystemInfo child in directory.EnumerateFileSystemInfos().ToList())
                    Delete(child);
            }
            item.Delete();
        }

        private static DateTime NewestActivity(FileSystemInfo item)
        {
            DateTime newest = Later(item.LastWriteTime, item.CreationTime);
            if (item is DirectoryInfo directory && !IsLink(directory))
            {
                // An unreadable subfolder throws here, so the whole folder is kept.
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = false,
                    AttributesToSkip = FileAttributes.ReparsePoint
                };
                foreach (FileSystemInfo child in directory.EnumerateFileSystemInfos("*", options))
                    newest = Later(newest, Later(child.LastWriteTime, child.CreationTime));
            }
            return newest;
        }

        private static bool IsLink(FileSystemInfo item) => item.Attributes.HasFlag(FileAttributes.ReparsePoint);

        private static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
    }

    /// <summary>Adds hosts entries that carry a marker, so they can be found and removed again.</summary>
    internal static class HostsFile
    {
        public const string Marker = "# SecHex-Unlink-Xbox";

        public static string SystemPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

        public static void Block(string hostsPath, IEnumerable<string> domains)
        {
            string current = File.Exists(hostsPath) ? File.ReadAllText(hostsPath) : "";
            var existing = new HashSet<string>(current.Split('\n').Select(line => line.Trim()));
            var toAdd = domains.Select(domain => $"127.0.0.1 {domain} {Marker}").Where(line => !existing.Contains(line)).ToList();
            if (toAdd.Count == 0)
                return;

            string separator = current.Length > 0 && !current.EndsWith('\n') ? "\r\n" : "";
            File.AppendAllText(hostsPath, separator + string.Join("\r\n", toAdd) + "\r\n");
        }
    }

    /// <summary>Builds the script that reverses "Unlink Xbox".</summary>
    internal static class XboxUndoScript
    {
        public static string Build(IReadOnlyDictionary<string, string> serviceStartTypes, IEnumerable<string> tasks, string hostsPath)
        {
            var script = new StringBuilder();
            script.Append("@echo off\r\nrem Reverses \"Unlink Xbox\". Right-click and choose Run as administrator.\r\n");
            foreach (var service in serviceStartTypes)
                script.Append($"sc config {service.Key} start= {service.Value}\r\n");
            foreach (string task in tasks)
                script.Append($"schtasks /Change /TN \"{task}\" /enable\r\n");
            script.Append("powershell -NoProfile -Command \"$p='").Append(hostsPath.Replace("'", "''"))
                .Append("'; $keep=@(Get-Content -LiteralPath $p | Where-Object { -not $_.EndsWith('").Append(HostsFile.Marker)
                .Append("') }); Set-Content -LiteralPath $p -Value $keep -Encoding Ascii\"\r\n");
            script.Append("pause\r\n");
            return script.ToString();
        }
    }

    /// <summary>
    /// Builds a script that puts back manually set IPv4 addresses, gateways, DNS servers and routes after an IP reset.
    /// "netsh interface dump" is not used because it leaves out gateways and DNS servers.
    /// </summary>
    internal static class NetworkUndoScript
    {
        private const string Services = @"SYSTEM\CurrentControlSet\Services";
        private const string Connections = @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";

        /// <returns>The script, or null if every adapter is on automatic settings and there is nothing to put back.</returns>
        public static string? Build()
        {
            var commands = new List<string>();
            using RegistryKey interfaces = Registry.LocalMachine.OpenSubKey(Services + @"\Tcpip\Parameters\Interfaces")
                ?? throw new InvalidOperationException("The network settings could not be read, so nothing was reset.");

            foreach (string id in interfaces.GetSubKeyNames())
            {
                using RegistryKey? connection = Registry.LocalMachine.OpenSubKey($@"{Connections}\{id}\Connection");
                if (connection?.GetValue("Name") is not string name)
                    continue;
                string adapter = $"name=\"{name.Replace("%", "%%")}\"";

                using RegistryKey? ipv4 = interfaces.OpenSubKey(id);
                string[] addresses = Values(ipv4, "IPAddress"), masks = Values(ipv4, "SubnetMask"), gateways = Values(ipv4, "DefaultGateway");
                if (ipv4?.GetValue("EnableDHCP") is 0 && addresses.Length > 0 && addresses.Length == masks.Length && addresses[0] != "0.0.0.0")
                {
                    commands.Add($"netsh interface ipv4 set address {adapter} static {addresses[0]} {masks[0]}{(gateways.Length > 0 ? " " + gateways[0] : "")}");
                    for (int i = 1; i < addresses.Length; i++)
                        commands.Add($"netsh interface ipv4 add address {adapter} {addresses[i]} {masks[i]}");
                }

                AddDnsServers(commands, "ipv4", adapter, ipv4);
                using RegistryKey? ipv6 = Registry.LocalMachine.OpenSubKey($@"{Services}\Tcpip6\Parameters\Interfaces\{id}");
                AddDnsServers(commands, "ipv6", adapter, ipv6);
            }

            using (RegistryKey? routes = Registry.LocalMachine.OpenSubKey(Services + @"\Tcpip\Parameters\PersistentRoutes"))
            {
                // Stored as value names: destination,mask,gateway,metric
                foreach (string[] route in (routes?.GetValueNames() ?? Array.Empty<string>()).Select(r => r.Split(',')).Where(r => r.Length == 4 && r[0] != "0.0.0.0"))
                    commands.Add($"route -p add {route[0]} mask {route[1]} {route[2]} metric {route[3]}");
            }

            if (commands.Count == 0)
                return null;
            return "@echo off\r\nchcp 65001 >nul\r\nrem Puts back your manual network settings. Right-click and choose Run as administrator.\r\n"
                + string.Join("\r\n", commands) + "\r\npause\r\n";
        }

        private static void AddDnsServers(List<string> commands, string family, string adapter, RegistryKey? key)
        {
            string[] servers = (key?.GetValue("NameServer") as string ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < servers.Length; i++)
                commands.Add(i == 0
                    ? $"netsh interface {family} set dnsservers {adapter} static {servers[i]} validate=no"
                    : $"netsh interface {family} add dnsservers {adapter} {servers[i]} index={i + 1} validate=no");
        }

        private static string[] Values(RegistryKey? key, string name) =>
            (key?.GetValue(name) as string[] ?? Array.Empty<string>()).Where(value => value.Length > 0).ToArray();
    }

    internal static class GuidText
    {
        /// <summary>A new GUID written the way the existing one is: with or without braces, upper or lower case.</summary>
        public static string NewLike(string? existing, string defaultFormat)
        {
            string format = string.IsNullOrEmpty(existing) ? defaultFormat : existing.StartsWith('{') ? "B" : "D";
            string text = Guid.NewGuid().ToString(format);
            return existing != null && existing.Any(char.IsLetter) && existing == existing.ToUpperInvariant() ? text.ToUpperInvariant() : text;
        }
    }

    internal static class BrowserCookies
    {
        public static List<string> Chrome(string localAppData)
        {
            string userData = Path.Combine(localAppData, "Google", "Chrome", "User Data");
            if (!Directory.Exists(userData))
                return new List<string>();

            // Current versions keep cookies in <profile>\Network; older ones kept them in the profile folder itself.
            return Directory.GetDirectories(userData)
                .Where(profile => Path.GetFileName(profile) == "Default" || Path.GetFileName(profile).StartsWith("Profile "))
                .SelectMany(profile => new[] { Path.Combine(profile, "Network", "Cookies"), Path.Combine(profile, "Cookies") })
                .Where(File.Exists).ToList();
        }

        public static List<string> Firefox(string roamingAppData)
        {
            string profiles = Path.Combine(roamingAppData, "Mozilla", "Firefox", "Profiles");
            if (!Directory.Exists(profiles))
                return new List<string>();
            return Directory.GetDirectories(profiles).Select(profile => Path.Combine(profile, "cookies.sqlite")).Where(File.Exists).ToList();
        }
    }

    internal static class DiscordModules
    {
        public static List<string> Find(string localAppData)
        {
            string discord = Path.Combine(localAppData, "Discord");
            if (!Directory.Exists(discord))
                return new List<string>();
            return Directory.GetDirectories(discord, "app-*").Select(app => Path.Combine(app, "modules")).Where(Directory.Exists)
                .SelectMany(modules => Directory.GetDirectories(modules, "discord_rpc-*")).ToList();
        }
    }

    internal static class CommandLine
    {
        public static (int ExitCode, string Output) Run(string fileName, params string[] arguments)
        {
            var startInfo = new ProcessStartInfo(fileName)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Could not start {fileName}.");
            Task<string> error = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output + error.Result);
        }
    }
}
