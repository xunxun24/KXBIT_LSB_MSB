using System;
using System.Security.Cryptography;

namespace FypKarls.Cryptography
{
    /// <summary>
    /// Payload Encryptor — uses AES-256-GCM authenticated encryption.
    /// 
    /// AES-GCM simultaneously provides:
    ///   - Confidentiality (encryption)
    ///   - Integrity (authentication tag)
    /// 
    /// Components:
    ///   - Nonce: 12-byte initialization vector (unique per encryption)
    ///   - Tag: 16-byte authentication tag (detects tampering)
    ///   - Ciphertext: Encrypted payload of equal length to plaintext
    /// </summary>
    public static class PayloadEncryptor
    {
        /// <summary>AES-GCM Nonce length in bytes (12 bytes / 96 bits).</summary>
        public const int NonceLength = 12;

        /// <summary>AES-GCM Authentication Tag length in bytes (16 bytes / 128 bits).</summary>
        public const int TagLength = 16;

        /// <summary>
        /// Encrypts plaintext bytes using AES-256-GCM.
        /// </summary>
        /// <param name="plaintext">Plaintext byte array.</param>
        /// <param name="key">256-bit (32-byte) symmetric encryption key.</param>
        /// <returns>Tuple containing (Ciphertext, Nonce, Tag).</returns>
        public static (byte[] Ciphertext, byte[] Nonce, byte[] Tag) Encrypt(byte[] plaintext, byte[] key)
        {
            if (plaintext == null || plaintext.Length == 0)
                throw new ArgumentException("Plaintext cannot be null or empty", nameof(plaintext));
            if (key == null || key.Length != 32)
                throw new ArgumentException("Key must be exactly 32 bytes (256 bits)", nameof(key));

            byte[] nonce = new byte[NonceLength];
            RandomNumberGenerator.Fill(nonce);

            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[TagLength];

            using var aes = new AesGcm(key, TagLength);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);

            return (ciphertext, nonce, tag);
        }

        /// <summary>
        /// Decrypts ciphertext bytes using AES-256-GCM.
        /// Throws CryptographicException if the key is incorrect or data has been tampered with.
        /// </summary>
        /// <param name="ciphertext">Ciphertext byte array.</param>
        /// <param name="key">256-bit symmetric encryption key.</param>
        /// <param name="nonce">12-byte nonce.</param>
        /// <param name="tag">16-byte authentication tag.</param>
        /// <returns>Decrypted plaintext byte array.</returns>
        /// <exception cref="CryptographicException">Thrown when authentication tag validation fails.</exception>
        public static byte[] Decrypt(byte[] ciphertext, byte[] key, byte[] nonce, byte[] tag)
        {
            if (ciphertext == null || ciphertext.Length == 0)
                throw new ArgumentException("Ciphertext cannot be null or empty", nameof(ciphertext));
            if (key == null || key.Length != 32)
                throw new ArgumentException("Key must be exactly 32 bytes (256 bits)", nameof(key));
            if (nonce == null || nonce.Length != NonceLength)
                throw new ArgumentException($"Nonce must be {NonceLength} bytes", nameof(nonce));
            if (tag == null || tag.Length != TagLength)
                throw new ArgumentException($"Tag must be {TagLength} bytes", nameof(tag));

            byte[] plaintext = new byte[ciphertext.Length];

            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);

            return plaintext;
        }
    }
}
