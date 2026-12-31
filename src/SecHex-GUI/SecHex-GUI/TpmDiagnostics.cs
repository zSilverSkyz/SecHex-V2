using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace SecHex_GUI
{
    /// <summary>
    /// Builds a read-only TPM report for the "TPM Info" button.
    /// Device presence and version come from TPM Base Services; status details come from the
    /// Win32_Tpm WMI provider. Only properties are read: no TPM method is called and nothing
    /// is written or changed.
    /// </summary>
    internal static class TpmDiagnostics
    {
        private const string WmiNamespace = @"root\CIMV2\Security\MicrosoftTpm";

        private const uint TbsInternalError = 0x80284001;
        private const uint TbsIoError = 0x80284006;
        private const uint TbsServiceNotRunning = 0x80284008;
        private const uint TbsTpmNotFound = 0x8028400F;
        private const uint TbsServiceDisabled = 0x80284010;
        private const uint TbsAccessDenied = 0x80284012;

        public static string BuildReport()
        {
            var report = new StringBuilder();
            report.AppendLine("TPM diagnostics (read-only)");
            report.AppendLine();
            report.AppendLine("Device (TPM Base Services)");
            AppendDeviceInfo(report);
            report.AppendLine();
            report.AppendLine("Identifiers (TPM2_GetCapability, read-only)");
            AppendIdentifiers(report);
            report.AppendLine();
            report.AppendLine("Status (Win32_Tpm)");
            AppendWindowsStatus(report);
            report.AppendLine();
            report.Append("No TPM settings were changed.");
            return report.ToString();
        }

        private static void AppendDeviceInfo(StringBuilder report)
        {
            try
            {
                var info = new TpmDeviceInfo { StructVersion = 1 };
                uint result = Tbsi_GetDeviceInfo((uint)Marshal.SizeOf<TpmDeviceInfo>(), ref info);
                if (result != 0)
                {
                    report.AppendLine("  Unavailable: " + DescribeTbsResult(result));
                    return;
                }

                report.AppendLine("  TPM version:     " + DescribeTpmVersion(info.TpmVersion));
                report.AppendLine("  Interface:       " + DescribeInterface(info.TpmInterfaceType));
                report.AppendLine("  Revision:        " + info.TpmImpRevision.ToString(CultureInfo.InvariantCulture));
            }
            catch (DllNotFoundException)
            {
                report.AppendLine("  Unavailable: TPM Base Services (tbs.dll) is not installed.");
            }
            catch (EntryPointNotFoundException)
            {
                report.AppendLine("  Unavailable: this version of Windows does not provide Tbsi_GetDeviceInfo.");
            }
            catch (Exception ex)
            {
                report.AppendLine("  Unavailable: " + FirstLine(ex.Message));
            }
        }

        private static void AppendWindowsStatus(StringBuilder report)
        {
            Type? locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType == null)
            {
                report.AppendLine("  Unavailable: Windows Management Instrumentation is not available.");
                return;
            }

            object? locator = null;
            object? services = null;
            object? resultSet = null;
            try
            {
                locator = Activator.CreateInstance(locatorType);
                if (locator == null)
                {
                    report.AppendLine("  Unavailable: the WMI scripting object could not be created.");
                    return;
                }

                dynamic locatorObject = locator;
                services = locatorObject.ConnectServer(".", WmiNamespace);
                dynamic serviceObject = services;
                resultSet = serviceObject.ExecQuery("SELECT * FROM Win32_Tpm");
                dynamic results = resultSet;

                int count = results.Count;
                if (count == 0)
                {
                    report.AppendLine("  The Win32_Tpm provider returned no instances.");
                    report.AppendLine("  A TPM may not be present or may be disabled in firmware.");
                    return;
                }

                for (int index = 1; index <= count; index++)
                {
                    dynamic tpm = results.Item(index);
                    AppendTpmProperties(report, tpm);
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("  Unavailable: " + DescribeWmiError(ex));
            }
            finally
            {
                ReleaseComObject(resultSet);
                ReleaseComObject(services);
                ReleaseComObject(locator);
            }
        }

        private static void AppendTpmProperties(StringBuilder report, dynamic tpm)
        {
            void Line(string label, Func<object?> read)
            {
                string value;
                try
                {
                    value = FormatValue(read());
                }
                catch (Exception)
                {
                    value = "Unavailable";
                }

                report.Append("  ").Append(label.PadRight(28)).Append(value).AppendLine();
            }

            Line("Spec version:", () => (object?)tpm.SpecVersion);
            Line("Manufacturer:", () => FormatManufacturerId(tpm.ManufacturerId));
            Line("Manufacturer version:", () => (object?)tpm.ManufacturerVersion);
            Line("Manufacturer version info:", () => (object?)tpm.ManufacturerVersionInfo);
            Line("Physical presence version:", () => (object?)tpm.PhysicalPresenceVersionInfo);
            Line("Enabled:", () => (object?)tpm.IsEnabled_InitialValue);
            Line("Activated:", () => (object?)tpm.IsActivated_InitialValue);
            Line("Owned:", () => (object?)tpm.IsOwned_InitialValue);
        }

        private static string DescribeTbsResult(uint result)
        {
            switch (result)
            {
                case TbsInternalError:
                    return "TPM Base Services reported an internal error. The TPM may be disabled or unavailable (0x80284001).";
                case TbsIoError:
                    return "an error occurred while communicating with the TPM (0x80284006).";
                case TbsServiceNotRunning:
                    return "the TPM Base Services service is not running (0x80284008).";
                case TbsTpmNotFound:
                    return "no compatible TPM was found. It may be disabled in firmware (0x8028400F).";
                case TbsServiceDisabled:
                    return "the TPM Base Services service is disabled (0x80284010).";
                case TbsAccessDenied:
                    return "access denied by TPM Base Services (0x80284012).";
                default:
                    return $"TPM Base Services returned error 0x{result:X8}.";
            }
        }

        private static string DescribeTpmVersion(uint version)
        {
            switch (version)
            {
                case 1:
                    return "1.2";
                case 2:
                    return "2.0";
                default:
                    return $"Unknown ({version.ToString(CultureInfo.InvariantCulture)})";
            }
        }

        private static string DescribeInterface(uint interfaceType)
        {
            switch (interfaceType)
            {
                case 1:
                    return "TPM 1.2 (I/O port or memory mapped)";
                case 2:
                    return "TrustZone";
                case 3:
                    return "Hardware TPM";
                case 4:
                    return "Software emulator";
                case 5:
                    return "SPB-attached TPM";
                default:
                    return $"Unknown ({interfaceType.ToString(CultureInfo.InvariantCulture)})";
            }
        }

        private static string DescribeWmiError(Exception ex)
        {
            Exception error = ex;
            if (error is TargetInvocationException && error.InnerException != null)
                error = error.InnerException;

            if (error is COMException)
            {
                switch (unchecked((uint)error.HResult))
                {
                    case 0x80041003:
                    case 0x80070005:
                        return "access denied by the Win32_Tpm provider. This program needs to run as administrator.";
                    case 0x8004100E:
                        return "the TPM WMI namespace is not available on this system.";
                    case 0x80041002:
                        return "the Win32_Tpm class was not found.";
                    default:
                        return $"WMI error 0x{unchecked((uint)error.HResult):X8}: {FirstLine(error.Message)}";
                }
            }

            return FirstLine(error.Message);
        }

        private static string FormatValue(object? value)
        {
            switch (value)
            {
                case null:
                    return "Not reported";
                case bool flag:
                    return flag ? "Yes" : "No";
                default:
                    string text = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    return text.Length == 0 ? "Not reported" : text;
            }
        }

        private static string FormatManufacturerId(object? value)
        {
            if (value == null)
                return "Not reported";

            try
            {
                uint id = value is uint unsigned ? unsigned : unchecked((uint)Convert.ToInt32(value, CultureInfo.InvariantCulture));
                byte[] bytes = { (byte)(id >> 24), (byte)(id >> 16), (byte)(id >> 8), (byte)id };
                var text = new StringBuilder(4);
                foreach (byte b in bytes)
                {
                    if (b == 0)
                        break;
                    if (b < 0x20 || b > 0x7E)
                    {
                        text.Clear();
                        break;
                    }
                    text.Append((char)b);
                }

                string raw = $"0x{id:X8}";
                return text.Length > 0 ? $"{text} ({raw})" : raw;
            }
            catch (Exception)
            {
                return "Unavailable";
            }
        }

        private static void ReleaseComObject(object? value)
        {
            if (value == null || !Marshal.IsComObject(value))
                return;

            try
            {
                Marshal.FinalReleaseComObject(value);
            }
            catch (Exception)
            {
                // Releasing is best-effort; the report has already been built.
            }
        }

        private static string FirstLine(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "Unknown error.";
            string trimmed = text.Trim();
            int newline = trimmed.IndexOfAny(new[] { '\r', '\n' });
            return newline < 0 ? trimmed : trimmed.Substring(0, newline);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TpmDeviceInfo
        {
            public uint StructVersion;
            public uint TpmVersion;
            public uint TpmInterfaceType;
            public uint TpmImpRevision;
        }

        [DllImport("tbs.dll", ExactSpelling = true)]
        private static extern uint Tbsi_GetDeviceInfo(uint size, ref TpmDeviceInfo info);

        // ---- TPM 2.0 identifiers ----
        // These come from the TPM2_GetCapability command, which only reads fixed capability
        // values (manufacturer, vendor, firmware, spec revision). It changes no TPM state and,
        // unlike the Win32_Tpm WMI query above, does not require administrator rights.

        // TPM 2.0 property tags (spec Part 2, "TPM_PT").
        private const uint PtFamilyIndicator = 0x100;
        private const uint PtLevel = 0x101;
        private const uint PtRevision = 0x102;
        private const uint PtManufacturer = 0x105;
        private const uint PtVendorString1 = 0x106;
        private const uint PtVendorString4 = 0x109;
        private const uint PtFirmwareVersion1 = 0x10B;
        private const uint PtFirmwareVersion2 = 0x10C;

        private static void AppendIdentifiers(StringBuilder report)
        {
            IReadOnlyDictionary<uint, uint> props;
            try
            {
                props = ReadFixedProperties();
            }
            catch (DllNotFoundException)
            {
                report.AppendLine("  Unavailable: TPM Base Services (tbs.dll) is not installed.");
                return;
            }
            catch (EntryPointNotFoundException)
            {
                report.AppendLine("  Unavailable: this version of Windows does not provide the TPM Base Services commands.");
                return;
            }
            catch (Exception ex)
            {
                report.AppendLine("  Unavailable: " + FirstLine(ex.Message));
                return;
            }

            if (props.Count == 0)
            {
                report.AppendLine("  No identifiers were returned (a TPM 2.0 may not be present).");
                return;
            }

            void Line(string label, string value) => report.Append("  ").Append(label.PadRight(28)).Append(value).AppendLine();

            if (props.TryGetValue(PtFamilyIndicator, out uint family))
                Line("Family:", AsciiFromUInt(family));
            if (props.TryGetValue(PtLevel, out uint level) && props.TryGetValue(PtRevision, out uint revision))
                Line("Spec level / revision:", $"{level} / {(revision / 100.0).ToString("0.00", CultureInfo.InvariantCulture)}");
            if (props.TryGetValue(PtManufacturer, out uint manufacturer))
                Line("Manufacturer:", DescribeManufacturer(manufacturer));

            var vendor = new StringBuilder();
            for (uint tag = PtVendorString1; tag <= PtVendorString4; tag++)
                if (props.TryGetValue(tag, out uint part))
                    vendor.Append(AsciiFromUInt(part));
            string vendorText = vendor.ToString().Trim();
            if (vendorText.Length > 0)
                Line("Vendor string:", vendorText);

            if (props.TryGetValue(PtFirmwareVersion1, out uint fw1) && props.TryGetValue(PtFirmwareVersion2, out uint fw2))
                Line("Firmware version:", $"{fw1 >> 16}.{fw1 & 0xFFFF}.{fw2 >> 16}.{fw2 & 0xFFFF}  (0x{fw1:X8} 0x{fw2:X8})");
        }

        private static IReadOnlyDictionary<uint, uint> ReadFixedProperties()
        {
            // version 2 context that includes the TPM 2.0 interface (includeTpm20 = bit 2).
            var contextParams = new TbsContextParams2 { Version = 2, Flags = 0x4 };
            uint created = Tbsi_Context_Create(ref contextParams, out IntPtr context);
            if (created != 0)
                throw new InvalidOperationException(DescribeTbsResult(created));

            try
            {
                // TPM2_GetCapability(capability = TPM_CAP_TPM_PROPERTIES, property = PT_FIXED, count = 32).
                byte[] command =
                {
                    0x80, 0x01,             // TPM_ST_NO_SESSIONS
                    0x00, 0x00, 0x00, 0x16, // commandSize = 22
                    0x00, 0x00, 0x01, 0x7A, // TPM_CC_GetCapability
                    0x00, 0x00, 0x00, 0x06, // TPM_CAP_TPM_PROPERTIES
                    0x00, 0x00, 0x01, 0x00, // property = PT_FIXED (0x100)
                    0x00, 0x00, 0x00, 0x20  // propertyCount = 32
                };

                byte[] response = new byte[4096];
                uint responseLen = (uint)response.Length;
                uint submitted = Tbsip_Submit_Command(context, 0, 200, command, (uint)command.Length, response, ref responseLen);
                if (submitted != 0)
                    throw new InvalidOperationException(DescribeTbsResult(submitted));

                return ParseProperties(response, (int)responseLen);
            }
            finally
            {
                Tbsip_Context_Close(context);
            }
        }

        private static IReadOnlyDictionary<uint, uint> ParseProperties(byte[] buffer, int length)
        {
            var map = new Dictionary<uint, uint>();
            // Header: tag(2) responseSize(4) responseCode(4); then moreData(1) capability(4) count(4).
            if (length < 19)
                return map;

            uint responseCode = ReadUInt32(buffer, 6);
            if (responseCode != 0)
                throw new InvalidOperationException($"the TPM returned response code 0x{responseCode:X8}.");

            int pos = 10 + 1 + 4;                     // skip moreData and the echoed capability
            uint count = ReadUInt32(buffer, pos);
            pos += 4;
            for (uint i = 0; i < count && pos + 8 <= length; i++)
            {
                uint property = ReadUInt32(buffer, pos);
                uint value = ReadUInt32(buffer, pos + 4);
                pos += 8;
                map[property] = value;
            }

            return map;
        }

        private static uint ReadUInt32(byte[] b, int offset) =>
            ((uint)b[offset] << 24) | ((uint)b[offset + 1] << 16) | ((uint)b[offset + 2] << 8) | b[offset + 3];

        private static string AsciiFromUInt(uint value)
        {
            byte[] bytes = { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };
            var text = new StringBuilder(4);
            foreach (byte b in bytes)
            {
                if (b == 0)
                    continue;
                text.Append(b >= 0x20 && b <= 0x7E ? (char)b : '.');
            }

            return text.ToString();
        }

        private static string DescribeManufacturer(uint id)
        {
            string ascii = AsciiFromUInt(id).Trim();
            string raw = $"0x{id:X8}";
            string friendly = ascii.ToUpperInvariant() switch
            {
                "AMD" => "AMD",
                "ATML" => "Atmel",
                "BRCM" => "Broadcom",
                "IBM" => "IBM",
                "IFX" => "Infineon",
                "INTC" => "Intel",
                "LEN" => "Lenovo",
                "MSFT" => "Microsoft (virtual TPM)",
                "NTC" => "Nuvoton",
                "QCOM" => "Qualcomm",
                "SMSC" => "SMSC",
                "STM" => "STMicroelectronics",
                "TXN" => "Texas Instruments",
                _ => ascii.Length > 0 ? ascii : raw
            };

            return ascii.Length > 0 ? $"{friendly} ({ascii}, {raw})" : raw;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TbsContextParams2
        {
            public uint Version;
            public uint Flags;
        }

        [DllImport("tbs.dll", ExactSpelling = true)]
        private static extern uint Tbsi_Context_Create(ref TbsContextParams2 contextParams, out IntPtr context);

        [DllImport("tbs.dll", ExactSpelling = true)]
        private static extern uint Tbsip_Context_Close(IntPtr context);

        [DllImport("tbs.dll", ExactSpelling = true)]
        private static extern uint Tbsip_Submit_Command(IntPtr context, uint locality, uint priority, byte[] inBuffer, uint inLength, byte[] outBuffer, ref uint outLength);
    }
}
