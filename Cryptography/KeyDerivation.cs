using System;
using System.Security.Cryptography;

namespace FypKarls.Cryptography
{
    /// <summary>
    /// Key Derivation — securely derives encryption keys from user passwords.
    /// 
    /// Employs PBKDF2-HMAC-SHA256 (standard cryptographic primitive).
    /// Raw passwords are never stored or used directly in operations.
    /// 
    /// Security model:
    ///   User Password + Salt → PBKDF2 (100k iterations) → 256-bit Cryptographic Key.
    /// </summary>
    public static class KeyDerivation
    {
        /// <summary>Default PBKDF2 iteration count (100,000).</summary>
        public const int DefaultIterations = 100_000;

        /// <summary>Default derived key length: 32 bytes (256 bits).</summary>
        public const int DefaultKeyLength = 32;

        /// <summary>Default cryptographic salt length: 16 bytes (128 bits).</summary>
        public const int DefaultSaltLength = 16;

        /// <summary>
        /// Derives a cryptographic key from a password and salt using PBKDF2-HMAC-SHA256.
        /// </summary>
        /// <param name="password">User passphrase.</param>
        /// <param name="salt">Cryptographic salt (randomly generated per embedding).</param>
        /// <param name="iterations">PBKDF2 iteration count.</param>
        /// <param name="keyLength">Length of output key in bytes.</param>
        /// <returns>Derived key bytes.</returns>
        public static byte[] DeriveKey(string password, byte[] salt,
            int iterations = DefaultIterations, int keyLength = DefaultKeyLength)
        {
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("Password cannot be null or empty", nameof(password));
            if (salt == null || salt.Length == 0)
                throw new ArgumentException("Salt cannot be null or empty", nameof(salt));

            using var pbkdf2 = new Rfc2898DeriveBytes(
                password,
                salt,
                iterations,
                HashAlgorithmName.SHA256);

            return pbkdf2.GetBytes(keyLength);
        }

        /// <summary>
        /// Generates a cryptographically secure random salt.
        /// </summary>
        /// <param name="length">Salt length in bytes (default: 16).</param>
        /// <returns>Random salt bytes.</returns>
        public static byte[] GenerateSalt(int length = DefaultSaltLength)
        {
            byte[] salt = new byte[length];
            RandomNumberGenerator.Fill(salt);
            return salt;
        }
    }
}
