using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

namespace SARIFF.API;

/// <summary>
/// M12: which connections may tell us the client's IP through X-Forwarded-For.
/// <list type="number">
/// <item>On Render (it sets RENDER=true) the proxy's address isn't published, so the header
/// is believed from any connection: Render's own proxy always sits in front and adds it.</item>
/// <item>ForwardedHeaders__KnownProxies = "10.0.0.2,10.0.0.3" (e.g. Caddy or Nginx on the VPS,
/// or a Cloudflare tunnel): believed only from those addresses.</item>
/// <item>Neither: believed only from this machine (127.0.0.1 / ::1), the ASP.NET default, so a
/// proxy on the same box works and nobody outside can fake their IP.</item>
/// </list>
/// </summary>
public static class ForwardedProxies
{
    public static void Apply(ForwardedHeadersOptions options, IConfiguration config)
    {
        var listed = (config["ForwardedHeaders:KnownProxies"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (listed.Length > 0)
        {
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var entry in listed)
            {
                if (IPAddress.TryParse(entry, out var address)) options.KnownProxies.Add(address);
                else throw new InvalidOperationException($"ForwardedHeaders:KnownProxies has an entry that isn't an IP address: '{entry}'");
            }
            return;
        }
        if (string.Equals(config["RENDER"], "true", StringComparison.OrdinalIgnoreCase))
        {
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        }
        // else: keep the defaults (loopback only).
    }
}
