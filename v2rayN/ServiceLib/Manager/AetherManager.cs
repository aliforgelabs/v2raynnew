namespace ServiceLib.Manager;

public class AetherManager
{
    private static readonly Lazy<AetherManager> _instance = new(() => new());
    public static AetherManager Instance => _instance.Value;

    private ProcessService? _processService;
    private const string _tag = "AetherManager";

    public bool IsRunning => _processService is { HasExited: false };

    public bool IsAetherRequired(Config config, ProfileItem? node)
    {
        if (node == null) return false;
        if (config?.AetherItem?.AutoRouteVlessTcp != false && node.ConfigType == EConfigType.VLESS)
        {
            var net = (node.GetNetwork() ?? node.Network ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(net) || net == "tcp" || net == "raw" || net == "none")
            {
                return true;
            }
        }
        return false;
    }

    public bool IsAetherRequired(Config config, ProfileItemModel? node)
    {
        if (node == null) return false;
        if (config?.AetherItem?.AutoRouteVlessTcp != false && node.ConfigType == EConfigType.VLESS)
        {
            var net = (node.Network ?? "").Trim().ToLowerInvariant();
            if (net.Contains("masque") || string.IsNullOrEmpty(net) || net == "tcp" || net == "raw" || net == "none")
            {
                return true;
            }
        }
        return false;
    }

    public string? GetAetherExePath()
    {
        var candidates = new[]
        {
            Utils.GetBinPath(Utils.GetExeName("aether"), "aether"),
            Utils.GetBinPath(Utils.GetExeName("aether")),
            Path.Combine(Utils.StartupPath(), "bin", "aether", Utils.GetExeName("aether")),
            Path.Combine(Utils.StartupPath(), Utils.GetExeName("aether"))
        };

        foreach (var p in candidates)
        {
            if (File.Exists(p))
            {
                return p;
            }
        }
        return null;
    }

    public string GetMasqueConfigPath()
    {
        return Path.Combine(Utils.GetConfigPath(), "aether-masque.toml");
    }

    public bool HasWarpKey()
    {
        var path = GetMasqueConfigPath();
        if (File.Exists(path))
        {
            try
            {
                var info = new FileInfo(path);
                return info.Length > 50;
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    public void EnsureMasqueConfig()
    {
        try
        {
            var target = GetMasqueConfigPath();
            if (File.Exists(target) && new FileInfo(target).Length > 50)
            {
                return;
            }

            var sources = new[]
            {
                Path.Combine(Utils.GetBinPath("", "aether"), "aether-masque.toml"),
                Path.Combine(Utils.GetBinPath(""), "aether-masque.toml"),
                Path.Combine(Utils.StartupPath(), "bin", "aether", "aether-masque.toml"),
                Path.Combine(Utils.StartupPath(), "aether-masque.toml")
            };

            foreach (var s in sources)
            {
                if (File.Exists(s))
                {
                    var targetDir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                    {
                        Directory.CreateDirectory(targetDir);
                    }
                    File.Copy(s, target, true);
                    Logging.SaveLog($"[{_tag}] Copied default aether-masque.toml from {s} to {target}");
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    public string BuildArguments(Config config)
    {
        var item = config.AetherItem ?? new();
        var port = item.ListenPort > 0 ? item.ListenPort : 10819;
        var args = new StringBuilder();

        args.Append($"--bind 127.0.0.1:{port} ");
        args.Append($"--protocol {(string.IsNullOrEmpty(item.Protocol) ? "masque" : item.Protocol)} ");
        args.Append($"--scan {(string.IsNullOrEmpty(item.ScanMode) ? "turbo" : item.ScanMode)} ");
        args.Append($"--ip {(string.IsNullOrEmpty(item.IpVersion) ? "v4" : item.IpVersion)} ");

        var sni = string.IsNullOrWhiteSpace(item.MasqueSni) ? "www.cloudflare.com" : item.MasqueSni.Trim();
        args.Append($"--masque-sni {sni} ");

        var masqueConfig = GetMasqueConfigPath();
        if (File.Exists(masqueConfig))
        {
            args.Append($"--masque-config \"{masqueConfig}\" ");
        }

        if (item.H2)
        {
            args.Append("--h2 ");
        }

        if (!string.IsNullOrWhiteSpace(item.TlsCiphers))
        {
            args.Append($"--tls-ciphers \"{item.TlsCiphers.Trim()}\" ");
        }

        if (item.QuickReconnect)
        {
            args.Append("--quick-reconnect ");
        }

        if (item.EnableFragment)
        {
            args.Append("--fragment ");
            if (!string.IsNullOrWhiteSpace(item.FragmentSize))
            {
                args.Append($"--fragment-size \"{item.FragmentSize.Trim()}\" ");
            }
            if (!string.IsNullOrWhiteSpace(item.FragmentDelay))
            {
                args.Append($"--fragment-delay \"{item.FragmentDelay.Trim()}\" ");
            }
        }

        if (item.EnableEch)
        {
            args.Append("--ech auto ");
            if (!string.IsNullOrWhiteSpace(item.EchDns))
            {
                args.Append($"--ech-dns \"{item.EchDns.Trim()}\" ");
            }
            if (!string.IsNullOrWhiteSpace(item.EchDomain))
            {
                args.Append($"--ech-domain \"{item.EchDomain.Trim()}\" ");
            }
        }

        if (!string.IsNullOrWhiteSpace(item.UpstreamProxy))
        {
            args.Append($"--upstream \"{item.UpstreamProxy.Trim()}\" ");
        }

        if (!string.IsNullOrWhiteSpace(item.CustomArguments))
        {
            args.Append($"{item.CustomArguments.Trim()} ");
        }

        return args.ToString().Trim();
    }

    public async Task<bool> StartAetherAsync(Config config, Func<bool, string, Task>? updateFunc)
    {
        await StopAetherAsync();

        var exePath = GetAetherExePath();
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
        {
            await (updateFunc?.Invoke(true, "[Aether MASQUE] aether executable not found! Expected at bin/aether/aether.exe") ?? Task.CompletedTask);
            return false;
        }

        EnsureMasqueConfig();

        if (!HasWarpKey())
        {
            await (updateFunc?.Invoke(false, "[Aether MASQUE] Notice: WARP key file not found. If this is first run, aether will attempt to register a key, or you can register it from settings.") ?? Task.CompletedTask);
        }

        var args = BuildArguments(config);
        await (updateFunc?.Invoke(false, $"[Aether MASQUE] Command: aether {args}") ?? Task.CompletedTask);

        try
        {
            _processService = new ProcessService(
                fileName: exePath,
                arguments: args,
                workingDirectory: Path.GetDirectoryName(exePath) ?? Utils.GetBinPath(""),
                displayLog: true,
                redirectInput: false,
                environmentVars: null,
                updateFunc: updateFunc
            );

            await _processService.StartAsync();

            if (_processService == null || _processService.HasExited)
            {
                throw new Exception("Aether process exited immediately after startup.");
            }

            CoreManager.Instance.AddProcessJob(_processService.Handle);

            var item = config.AetherItem ?? new();
            var port = item.ListenPort > 0 ? item.ListenPort : 10819;
            var timeoutSec = item.StartupTimeoutSec > 0 ? item.StartupTimeoutSec : 45;
            var timeoutMs = timeoutSec * 1000;

            await (updateFunc?.Invoke(false, $"[Aether MASQUE] ⏳ در حال اسکن اندپوینت‌های کلودفلر و برقراری تونل (مهلت اسکن: {timeoutSec} ثانیه)...") ?? Task.CompletedTask);

            var isReady = await WaitForAetherPort(port, timeoutMs, updateFunc);

            if (isReady)
            {
                return true;
            }
            else
            {
                await (updateFunc?.Invoke(true, $"[Aether MASQUE] ❌ خطا: پورت 127.0.0.1:{port} پس از {timeoutSec} ثانیه پاسخ نداد! تونل MASQUE فعال نشد.") ?? Task.CompletedTask);
                return false;
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            await (updateFunc?.Invoke(true, $"[Aether MASQUE] Failed to start: {ex.Message}") ?? Task.CompletedTask);
            return false;
        }
    }

    public async Task StopAetherAsync()
    {
        try
        {
            if (_processService != null)
            {
                await _processService.StopAsync();
                _processService.Dispose();
                _processService = null;
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    public async Task<bool> RegisterWarpKeyAsync(Config config, string? upstreamProxy = null, Func<bool, string, Task>? updateFunc = null)
    {
        var exePath = GetAetherExePath();
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
        {
            await (updateFunc?.Invoke(true, "[Aether] aether.exe not found.") ?? Task.CompletedTask);
            return false;
        }

        var masqueConfig = GetMasqueConfigPath();
        var targetDir = Path.GetDirectoryName(masqueConfig);
        if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
        {
            Directory.CreateDirectory(targetDir);
        }

        var args = $"--register masque --masque-config \"{masqueConfig}\"";
        if (!string.IsNullOrWhiteSpace(upstreamProxy))
        {
            args += $" --upstream \"{upstreamProxy.Trim()}\"";
        }
        else if (!string.IsNullOrWhiteSpace(config.AetherItem?.UpstreamProxy))
        {
            args += $" --upstream \"{config.AetherItem.UpstreamProxy.Trim()}\"";
        }

        await (updateFunc?.Invoke(false, $"[Aether] Registering WARP key: aether {args}...") ?? Task.CompletedTask);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? Utils.GetBinPath(""),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return false;

            var outputTask = proc.StandardOutput.ReadToEndAsync();
            var errorTask = proc.StandardError.ReadToEndAsync();

            await proc.WaitForExitAsync();
            var output = await outputTask;
            var error = await errorTask;

            if (HasWarpKey())
            {
                await (updateFunc?.Invoke(false, "[Aether] WARP key registration succeeded!") ?? Task.CompletedTask);
                return true;
            }
            else
            {
                var msg = string.IsNullOrWhiteSpace(error) ? output : error;
                await (updateFunc?.Invoke(true, $"[Aether] Registration failed: {msg}") ?? Task.CompletedTask);
                return false;
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            await (updateFunc?.Invoke(true, $"[Aether] Registration error: {ex.Message}") ?? Task.CompletedTask);
            return false;
        }
    }

    public static Outbounds4Ray CreateAetherOutbound(int port)
    {
        return new Outbounds4Ray
        {
            tag = "aether",
            protocol = "socks",
            settings = new Outboundsettings4Ray
            {
                servers =
                [
                    new Dictionary<string, object>
                    {
                        { "address", "127.0.0.1" },
                        { "port", port }
                    }
                ]
            }
        };
    }

    private async Task<bool> WaitForAetherPort(int port, int timeoutMs, Func<bool, string, Task>? updateFunc = null)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        var token = cts.Token;
        ReadOnlyMemory<byte> greeting = new byte[] { 0x05, 0x01, 0x00 };
        var buf = new byte[2];
        var sw = Stopwatch.StartNew();
        var lastLogSec = 0;
        var totalSec = timeoutMs / 1000;

        while (!token.IsCancellationRequested)
        {
            if (_processService == null || _processService.HasExited)
            {
                Logging.SaveLog($"[{_tag}] Aether process terminated while waiting for SOCKS5 port.");
                return false;
            }

            try
            {
                using var tcp = new TcpClient();
                using var attemptCts = new CancellationTokenSource(300);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, attemptCts.Token);
                await tcp.ConnectAsync(Global.Loopback, port, linkedCts.Token);
                var stream = tcp.GetStream();
                await stream.WriteAsync(greeting, linkedCts.Token);
                var read = await stream.ReadAsync(buf.AsMemory(0, 2), linkedCts.Token);
                if (read == 2 && buf[0] == 0x05)
                {
                    sw.Stop();
                    var elapsed = sw.ElapsedMilliseconds / 1000.0;
                    await (updateFunc?.Invoke(false, $"[Aether MASQUE] 🟢 تونل MASQUE با موفقیت روی 127.0.0.1:{port} فعال شد (زمان اسکن و اتصال: {elapsed:F1} ثانیه)") ?? Task.CompletedTask);
                    return true;
                }
            }
            catch
            {
                var curSec = (int)(sw.ElapsedMilliseconds / 1000);
                if (curSec >= lastLogSec + 5 && curSec < totalSec)
                {
                    lastLogSec = curSec;
                    await (updateFunc?.Invoke(false, $"[Aether MASQUE] ⏳ در حال اسکن سرورها و اتصال به تونل... ({curSec}s / {totalSec}s)") ?? Task.CompletedTask);
                }

                try
                {
                    await Task.Delay(250, token);
                }
                catch
                {
                    return false;
                }
            }
        }
        return false;
    }

    public static async Task<int> GetSocks5TcpingTime(string url, int port, int socksPort, CancellationToken ct = default)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            using var tcpClient = new TcpClient();
            await tcpClient.ConnectAsync(Global.Loopback, socksPort, linkedCts.Token).ConfigureAwait(false);
            var stream = tcpClient.GetStream();

            // SOCKS5 Handshake
            await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x00 }, linkedCts.Token);
            var authResp = new byte[2];
            var read = await stream.ReadAsync(authResp.AsMemory(0, 2), linkedCts.Token);
            if (read != 2 || authResp[0] != 0x05 || authResp[1] != 0x00) return -1;

            // SOCKS5 Connect Request
            using var ms = new MemoryStream();
            ms.WriteByte(0x05); // VER
            ms.WriteByte(0x01); // CMD: CONNECT
            ms.WriteByte(0x00); // RSV
            if (IPAddress.TryParse(url, out var ip))
            {
                if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    ms.WriteByte(0x01); // IPv4
                    ms.Write(ip.GetAddressBytes());
                }
                else
                {
                    ms.WriteByte(0x04); // IPv6
                    ms.Write(ip.GetAddressBytes());
                }
            }
            else
            {
                var domainBytes = Encoding.UTF8.GetBytes(url);
                ms.WriteByte(0x03); // DOMAIN
                ms.WriteByte((byte)domainBytes.Length);
                ms.Write(domainBytes);
            }
            // Port (Big Endian)
            ms.WriteByte((byte)(port >> 8));
            ms.WriteByte((byte)(port & 0xFF));

            var req = ms.ToArray();
            await stream.WriteAsync(req.AsMemory(), linkedCts.Token);

            var resp = new byte[10];
            var respLen = await stream.ReadAsync(resp.AsMemory(0, 10), linkedCts.Token);
            if (respLen >= 4 && resp[1] == 0x00) // REP = 0x00 Success
            {
                timer.Stop();
                return (int)timer.ElapsedMilliseconds;
            }
            return -1;
        }
        catch
        {
            return -1;
        }
    }
}