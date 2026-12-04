using System;
using System.Security.Cryptography;

namespace FypKarls.Cryptography
{
    /// <summary>
    /// Integrity Verifier — HMAC-SHA256.
    /// 
    /// Computes and verifies HMAC over the assembled payload structure,
    /// authenticating the extracted bitstream prior to attempting decryption.
    /// 
    /// Applications:
    ///   - Validates that the ROI mask and key match the original embedding parameters.
    ///   - Detects image tampering and bit corruption.
    ///   - Fast fail-safe reject when an incorrect password is supplied.
    /// </summary>
    public static class IntegrityVerifier
    {
        /// <summary>HMAC-SHA256 output length in bytes.</summary>
        public const int HmacLength = 32;

        /// <summary>
        /// Computes HMAC-SHA256 over the provided data.
        /// </summary>
        /// <param name="key">Authentication key.</param>
        /// <param name="data">Data to authenticate.</param>
        /// <returns>32-byte HMAC digest.</returns>
        public static byte[] ComputeHmac(byte[] key, byte[] data)
        {
            if (key == null || key.Length == 0)
                throw new ArgumentException("Key cannot be null or empty", nameof(key));
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            using var hmac = new HMACSHA256(key);
            return hmac.ComputeHash(data);
        }

        /// <summary>
        /// Verifies HMAC-SHA256 digest using constant-time comparison to prevent timing attacks.
        /// </summary>
        /// <param name="key">Authentication key.</param>
        /// <param name="data">Input data.</param>
        /// <param name="expectedHmac">Expected HMAC digest.</param>
        /// <returns>True if digest matches; otherwise false.</returns>
        public static bool VerifyHmac(byte[] key, byte[] data, byte[] expectedHmac)
        {
            if (key == null || key.Length == 0) return false;
            if (data == null || expectedHmac == null) return false;
            if (expectedHmac.Length != HmacLength) return false;

            byte[] computed = ComputeHmac(key, data);
            return CryptographicOperations.FixedTimeEquals(computed, expectedHmac);
        }
    }
}
