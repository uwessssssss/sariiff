using System.Security.Cryptography;
using System.Text;

namespace SARIFF.Infrastructure.Services;

/// <summary>M10: how a trusted-device id is stored. Only this hash reaches the database.</summary>
public static class DeviceTrust
{
    public const string Prefix = "sha256:";

    public static string Hash(string rawDeviceId) =>
        Prefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("trusted-device:" + rawDeviceId)));

    public static bool IsHashed(string stored) => stored.StartsWith(Prefix, StringComparison.Ordinal);
}
