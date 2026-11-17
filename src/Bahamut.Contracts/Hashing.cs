using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Bahamut.Contracts;

public static class Hashing
{
    public static string Sha256(string text) =>
        "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Hash of the canonical JSON form; property order follows the record declaration.</summary>
    public static string Sha256Of<T>(T value) =>
        Sha256(JsonSerializer.Serialize(value, BahamutJson.Options));
}
