using System.Security.Cryptography;
using System.Text;

namespace WoollyDesk.Windows.Icons;

public static class HashUtil
{
    public static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static string Sha256Hex(string text) =>
        Sha256Hex(Encoding.UTF8.GetBytes(text));
}