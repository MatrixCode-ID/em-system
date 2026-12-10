using System.Security.Cryptography;
using System.Text;

namespace Em.Api.Shared;

/// <summary>
/// AES-GCM envelope for secrets the engine keeps in its database (SMTP passwords, the push service account key).
/// Layout: version (1 byte, value 1), nonce (12), tag (16), ciphertext. The 32-byte key is stored apart from the
/// envelope, in its own <c>ta_Meta</c> row per feature. The layout is persisted: never change it.
/// </summary>
internal static class EmSecretBox
{
   private const int Header = 29;

   /// <summary>Encrypts <paramref name="text"/> with <paramref name="key"/>.</summary>
   public static byte[] Encrypt(byte[] key, string text) {
      var plain = Encoding.UTF8.GetBytes(text);
      try {
         var data = new byte[Header + plain.Length];
         data[0] = 1;
         RandomNumberGenerator.Fill(data.AsSpan(1, 12));
         using var aes = new AesGcm(key, 16);
         aes.Encrypt(data.AsSpan(1, 12), plain, data.AsSpan(Header), data.AsSpan(13, 16));
         return data;
      }
      finally { CryptographicOperations.ZeroMemory(plain); }
   }

   /// <summary>Decrypts an envelope made by <see cref="Encrypt"/>.</summary>
   /// <param name="key">The key the envelope was made with.</param>
   /// <param name="data">The envelope.</param>
   /// <param name="label">Name of the secret for the error message, for example <c>SMTP</c>.</param>
   /// <exception cref="CryptographicException">The envelope is malformed, or the key does not match.</exception>
   public static string Decrypt(byte[] key, byte[] data, string label) {
      if (data.Length < Header || data[0] != 1) throw new CryptographicException($"Invalid {label} secret format.");
      var plain = new byte[data.Length - Header];
      try {
         using var aes = new AesGcm(key, 16);
         aes.Decrypt(data.AsSpan(1, 12), data.AsSpan(Header), data.AsSpan(13, 16), plain);
         return Encoding.UTF8.GetString(plain);
      }
      finally { CryptographicOperations.ZeroMemory(plain); }
   }
}
