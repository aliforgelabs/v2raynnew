using Avalonia.Input.Platform;

namespace v2rayN.Desktop.Common;

internal class AvaUtils
{
    public static async Task<string?> GetClipboardData(Window owner)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(owner)?.Clipboard;
            if (clipboard == null)
            {
                return null;
            }

            return await clipboard.TryGetTextAsync();
        }
        catch
        {
            return null;
        }
    }

    public static async Task SetClipboardData(Visual? visual, string strData)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(visual)?.Clipboard;
            if (clipboard == null)
            {
                return;
            }

            await clipboard.SetTextAsync(strData);
        }
        catch
        {
        }
    }

    public static WindowIcon? GetAppIcon(ESysProxyType sysProxyType)
    {
        try
        {
            var index = (int)sysProxyType + 1;
            var fileName = Utils.GetPath($"NotifyIcon{index}.ico");
            if (File.Exists(fileName))
            {
                return new(fileName);
            }

            var localAsset = Path.Combine(Utils.StartupPath(), "Assets", $"NotifyIcon{index}.ico");
            if (File.Exists(localAsset))
            {
                return new(localAsset);
            }

            var uris = new[]
            {
                new Uri(Path.Combine(Global.AvaAssets, $"NotifyIcon{index}.ico")),
                new Uri($"avares://v2rayN/Assets/NotifyIcon{index}.ico"),
                new Uri($"avares://PattN/Assets/NotifyIcon{index}.ico")
            };

            foreach (var u in uris)
            {
                if (AssetLoader.Exists(u))
                {
                    using var s = AssetLoader.Open(u);
                    using var bmp = new Bitmap(s);
                    return new(bmp);
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("GetAppIcon", ex);
        }

        return null;
    }
}
