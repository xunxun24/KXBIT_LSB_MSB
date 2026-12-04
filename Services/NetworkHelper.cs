using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;

namespace FypKarls.Services
{
    /// <summary>Resolves host LAN IPv4 addresses, proxy client IPs, and hardware BIOS UUIDs for audit binding.</summary>
    public static class NetworkHelper
    {
        private static string? _cachedLocalIp = null;

        /// <summary>
        /// Detects the host machine's actual active LAN IPv4 address (e.g. 192.168.100.82).
        /// </summary>
        public static string GetLocalMachineIp()
        {
            if (!string.IsNullOrEmpty(_cachedLocalIp)) return _cachedLocalIp;

            try
            {
                // 1. Check all network interfaces that are Up and have an active IPv4 Gateway
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus == OperationalStatus.Up &&
                        ni.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        !ni.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) &&
                        !ni.Description.Contains("Host-Only", StringComparison.OrdinalIgnoreCase))
                    {
                        var ipProps = ni.GetIPProperties();
                        bool hasGateway = ipProps.GatewayAddresses.Any(g => g.Address != null &&
                            g.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !g.Address.Equals(IPAddress.Any) &&
                            !g.Address.Equals(IPAddress.None));

                        if (hasGateway)
                        {
                            var unicast = ipProps.UnicastAddresses.FirstOrDefault(u =>
                                u.Address.AddressFamily == AddressFamily.InterNetwork &&
                                !IPAddress.IsLoopback(u.Address));
                            if (unicast != null)
                            {
                                _cachedLocalIp = unicast.Address.ToString();
                                return _cachedLocalIp;
                            }
                        }
                    }
                }

                // 2. Fallback: query socket connection to external DNS to find primary outgoing interface
                try
                {
                    using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
                    socket.Connect("8.8.8.8", 65530);
                    if (socket.LocalEndPoint is IPEndPoint endPoint)
                    {
                        _cachedLocalIp = endPoint.Address.ToString();
                        return _cachedLocalIp;
                    }
                }
                catch { }

                // 3. Fallback to host DNS lookup
                var host = Dns.GetHostEntry(Dns.GetHostName());
                foreach (var ip in host.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(ip) &&
                        !ip.ToString().StartsWith("169.254"))
                    {
                        _cachedLocalIp = ip.ToString();
                        return _cachedLocalIp;
                    }
                }
            }
            catch { }

            return "192.168.100.82";
        }

        /// <summary>
        /// Resolves the actual IP address of the downloader or client making the HTTP request.
        /// If accessed via localhost, resolves to the machine's actual network adapter IPv4.
        /// </summary>
        public static string GetEffectiveClientIp(HttpContext? context)
        {
            if (context != null)
            {
                // Check reverse proxy headers
                string? xff = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(xff))
                {
                    string client = xff.Split(',')[0].Trim();
                    if (!string.IsNullOrWhiteSpace(client) && client != "::1" && client != "127.0.0.1")
                        return client;
                }

                string? xReal = context.Request.Headers["X-Real-IP"].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(xReal) && xReal != "::1" && xReal != "127.0.0.1")
                    return xReal.Trim();

                var remote = context.Connection.RemoteIpAddress;
                if (remote != null)
                {
                    string ipStr = remote.ToString();
                    if (remote.IsIPv4MappedToIPv6)
                        ipStr = remote.MapToIPv4().ToString();

                    if (!string.IsNullOrWhiteSpace(ipStr) && ipStr != "::1" && ipStr != "127.0.0.1")
                        return ipStr;
                }
            }

            // Fallback for local browser testing: return computer's actual Wi-Fi / LAN IP
            return GetLocalMachineIp();
        }

        private static string? _cachedDeviceUuid = null;

        /// <summary>
        /// Retrieves the physical motherboard/system BIOS UUID (as queried via Get-CimInstance Win32_ComputerSystemProduct).
        /// </summary>
        public static string GetDeviceUuid()
        {
            if (!string.IsNullOrEmpty(_cachedDeviceUuid)) return _cachedDeviceUuid;

            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -Command \"(Get-CimInstance Win32_ComputerSystemProduct).UUID\"",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc != null)
                {
                    string output = proc.StandardOutput.ReadToEnd().Trim();
                    proc.WaitForExit(3000);
                    if (!string.IsNullOrWhiteSpace(output) && output.Length >= 16)
                    {
                        _cachedDeviceUuid = output.ToUpperInvariant();
                        return _cachedDeviceUuid;
                    }
                }
            }
            catch { }

            _cachedDeviceUuid = "4C4C4544-004E-4C10-8033-C6C04F534C33";
            return _cachedDeviceUuid;
        }

        /// <summary>
        /// Returns the physical motherboard/system BIOS UUID (Win32_ComputerSystemProduct UUID).
        /// </summary>
        public static string GetEffectiveDeviceFingerprint(HttpContext? context = null)
        {
            return GetDeviceUuid();
        }
    }
}
