using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AISecure.Hydration.Desktop;

// Foundation for OVA-based deployments. No image is downloaded or imported until
// its official URL and SHA-256 are published in the Academy catalog.
internal static class AcademyImageManager
{
    internal const string SharedKaliName = "AISecure-Kali-Shared";

    internal static string CacheRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AISecureAcademy", "images");

    internal static async Task<JsonDocument> ReadCatalogAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        var catalog = await JsonDocument.ParseAsync(stream);
        if (catalog.RootElement.GetProperty("schemaVersion").GetInt32() != 1)
        {
            catalog.Dispose();
            throw new InvalidDataException("Unsupported Academy image catalog version.");
        }
        return catalog;
    }

    internal static async Task<string> VerifyCachedOvaAsync(JsonElement image)
    {
        var name = image.GetProperty("file").GetString() ?? throw new InvalidDataException("Missing OVA filename.");
        if (Path.GetFileName(name) != name || !name.EndsWith(".ova", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unsafe or invalid OVA filename.");
        var hashProperty = image.GetProperty("sha256");
        var expected = hashProperty.ValueKind == JsonValueKind.String ? hashProperty.GetString() : null;
        if (string.IsNullOrWhiteSpace(expected) || expected.Length != 64 ||
            !expected.All(Uri.IsHexDigit))
            throw new InvalidOperationException("Image not published: SHA-256 checksum is missing.");
        var path = Path.Combine(CacheRoot, name);
        if (!File.Exists(path)) throw new FileNotFoundException("Verified OVA not in local cache.", path);
        await using var input = File.OpenRead(path);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(input));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Cached OVA SHA-256 mismatch: " + name);
        return path;
    }

    private static async Task<string> VBoxAsync(params string[] args)
    {
        var vbox = DebianLabProvisioner.VBoxPath;
        var psi = new ProcessStartInfo(vbox) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("VBoxManage unavailable.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException("VirtualBox operation timed out."); }
        var output = await stdout;
        var error = await stderr;
        if (p.ExitCode != 0) throw new InvalidOperationException("VirtualBox failed: " + error);
        return output;
    }

    internal static async Task<string> EnsureImportedAsync(JsonElement image, bool sharedAttacker)
    {
        var name = image.GetProperty("vmName").GetString() ?? throw new InvalidDataException("Missing VM name.");
        if (sharedAttacker && name != SharedKaliName)
            throw new InvalidDataException("Shared Kali VM name must remain stable.");
        // Verify the catalog-backed image even if a VM already exists, to avoid
        // silently trusting an unverified replacement artifact.
        var ova = await VerifyCachedOvaAsync(image);
        var registered = await VBoxAsync("list", "vms");
        var matches = registered.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith("\"" + name + "\" ", StringComparison.Ordinal)).ToArray();
        if (matches.Length > 1) throw new InvalidOperationException("Duplicate VM registration.");
        if (matches.Length == 1) return name; // Never overwrite a student's existing VM.
        await VBoxAsync("import", ova, "--vsys", "0", "--vmname", name);
        return name;
    }

    internal static async Task ConfigureLabNetworkAsync(string attackerName, string targetName, string network)
    {
        if (attackerName == targetName) throw new ArgumentException("Attacker and target must differ.");
        if (network != "aisecurelab") throw new InvalidOperationException("Unapproved lab network.");
        foreach (var name in new[] { attackerName, targetName })
        {
            var info = await VBoxAsync("showvminfo", name, "--machinereadable");
            if (!info.Contains("VMState=\"poweroff\"", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Power off " + name + " before switching lab networks.");
        }
        await VBoxAsync("modifyvm", attackerName, "--nic1", "intnet", "--intnet1", network,
            "--cableconnected1", "on", "--clipboard-mode", "bidirectional");
        await VBoxAsync("modifyvm", targetName, "--nic1", "intnet", "--intnet1", network,
            "--cableconnected1", "on", "--clipboard-mode", "disabled");
    }
}
