using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FloatingLyrics;

internal static class NeteaseWebForm
{
    // These are protocol constants published in the NetEase web player's script.
    private static readonly byte[] Iv = Encoding.ASCII.GetBytes("0102030405060708");
    private static readonly byte[] WebKey = Encoding.ASCII.GetBytes("0CoJUm6Qyw8W8jud");
    private static readonly BigInteger PublicModulus = new(Convert.FromHexString(
        "E0B509F6259DF8642DBC35662901477DF22677EC152B5FF68ACE615BB7B725152B3AB17A876AEA8A5AA76D2E41762" +
        "9EC4EE341F56135FCCF695280104E0312ECBDA92557C93870114AF6C9D05C4F7F0C3685B7A46BEE255932575CCE10B42" +
        "4D813CFE4875D3E82047B97DDEF52741D546B8E289DC6935B3ECE0462DB0A22B8E7"), isUnsigned: true, isBigEndian: true);

    public static (string Key, string Value)[] Encode(Dictionary<string, object> form)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var exchangeKey = new byte[16];
        for (int index = 0; index < exchangeKey.Length; index++)
            exchangeKey[index] = (byte)alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        using Aes aes = Aes.Create();
        aes.Key = WebKey;
        byte[] firstLayer = aes.EncryptCbc(JsonSerializer.SerializeToUtf8Bytes(form), Iv, PaddingMode.PKCS7);
        aes.Key = exchangeKey;
        string encrypted = Convert.ToBase64String(aes.EncryptCbc(
            Encoding.ASCII.GetBytes(Convert.ToBase64String(firstLayer)), Iv, PaddingMode.PKCS7));

        // The web player interprets the ASCII bytes as a little-endian RSA message.
        var message = new BigInteger(exchangeKey, isUnsigned: true);
        BigInteger wrapped = BigInteger.ModPow(message, 65537, PublicModulus);
        string key = wrapped.ToString("x", CultureInfo.InvariantCulture).TrimStart('0').PadLeft(256, '0');
        return new[] { ("params", encrypted), ("encSecKey", key) };
    }
}
