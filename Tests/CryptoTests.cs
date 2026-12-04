using System;
using System.Text;
using Xunit;
using FypKarls.Cryptography;
using FypKarls.Steganography;

namespace FypKarls.Tests
{
    /// <summary>
    /// Cryptography module unit tests.
    /// Covers key derivation, AES-GCM encryption/decryption, and HMAC integrity verification.
    /// </summary>
    public class CryptoTests
    {
        // ==================== KeyDerivation Tests ====================

        [Fact]
        public void DeriveKey_SameInputs_SameOutput()
        {
            byte[] salt = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
            
            byte[] key1 = KeyDerivation.DeriveKey("password", salt);
            byte[] key2 = KeyDerivation.DeriveKey("password", salt);

            Assert.Equal(key1, key2);
        }

        [Fact]
        public void DeriveKey_DifferentPasswords_DifferentKeys()
        {
            byte[] salt = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
            
            byte[] key1 = KeyDerivation.DeriveKey("password1", salt);
            byte[] key2 = KeyDerivation.DeriveKey("password2", salt);

            Assert.NotEqual(key1, key2);
        }

        [Fact]
        public void DeriveKey_DifferentSalts_DifferentKeys()
        {
            byte[] salt1 = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
            byte[] salt2 = new byte[] { 16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1 };
            
            byte[] key1 = KeyDerivation.DeriveKey("password", salt1);
            byte[] key2 = KeyDerivation.DeriveKey("password", salt2);

            Assert.NotEqual(key1, key2);
        }

        [Fact]
        public void DeriveKey_OutputIs32Bytes()
        {
            byte[] salt = KeyDerivation.GenerateSalt();
            byte[] key = KeyDerivation.DeriveKey("password", salt);
            Assert.Equal(32, key.Length);
        }

        [Fact]
        public void GenerateSalt_CorrectLength()
        {
            byte[] salt = KeyDerivation.GenerateSalt();
            Assert.Equal(16, salt.Length);
        }

        [Fact]
        public void GenerateSalt_TwoCallsProduceDifferentValues()
        {
            byte[] salt1 = KeyDerivation.GenerateSalt();
            byte[] salt2 = KeyDerivation.GenerateSalt();
            Assert.NotEqual(salt1, salt2);
        }

        // ==================== PayloadEncryptor Tests ====================

        [Fact]
        public void EncryptDecrypt_RoundTrip()
        {
            byte[] key = KeyDerivation.DeriveKey("testkey", KeyDerivation.GenerateSalt());
            byte[] plaintext = Encoding.UTF8.GetBytes("Hello, KARLS Encryption!");

            var (ciphertext, nonce, tag) = PayloadEncryptor.Encrypt(plaintext, key);
            byte[] decrypted = PayloadEncryptor.Decrypt(ciphertext, key, nonce, tag);

            Assert.Equal(plaintext, decrypted);
        }

        [Fact]
        public void Decrypt_WrongKey_ThrowsCryptographicException()
        {
            byte[] key1 = KeyDerivation.DeriveKey("correctKey", KeyDerivation.GenerateSalt());
            byte[] key2 = KeyDerivation.DeriveKey("wrongKey", KeyDerivation.GenerateSalt());
            byte[] plaintext = Encoding.UTF8.GetBytes("Secret data");

            var (ciphertext, nonce, tag) = PayloadEncryptor.Encrypt(plaintext, key1);

            Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() =>
                PayloadEncryptor.Decrypt(ciphertext, key2, nonce, tag));
        }

        [Fact]
        public void Decrypt_TamperedCiphertext_ThrowsCryptographicException()
        {
            byte[] key = KeyDerivation.DeriveKey("testkey", KeyDerivation.GenerateSalt());
            byte[] plaintext = Encoding.UTF8.GetBytes("Tamper test");

            var (ciphertext, nonce, tag) = PayloadEncryptor.Encrypt(plaintext, key);

            // Tamper ciphertext
            ciphertext[0] ^= 0xFF;

            Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() =>
                PayloadEncryptor.Decrypt(ciphertext, key, nonce, tag));
        }

        [Fact]
        public void Encrypt_CiphertextSameLength_AsPlaintext()
        {
            byte[] key = KeyDerivation.DeriveKey("testkey", KeyDerivation.GenerateSalt());
            byte[] plaintext = new byte[100];

            var (ciphertext, _, _) = PayloadEncryptor.Encrypt(plaintext, key);

            Assert.Equal(plaintext.Length, ciphertext.Length);
        }

        // ==================== IntegrityVerifier Tests ====================

        [Fact]
        public void ComputeAndVerify_Hmac_Success()
        {
            byte[] key = Encoding.UTF8.GetBytes("hmac_key_12345678901234567890123");
            byte[] data = Encoding.UTF8.GetBytes("Test data for HMAC verification");

            byte[] hmac = IntegrityVerifier.ComputeHmac(key, data);
            Assert.Equal(32, hmac.Length);
            Assert.True(IntegrityVerifier.VerifyHmac(key, data, hmac));
        }

        [Fact]
        public void VerifyHmac_TamperedData_Fails()
        {
            byte[] key = Encoding.UTF8.GetBytes("hmac_key_12345678901234567890123");
            byte[] data = Encoding.UTF8.GetBytes("Original data");

            byte[] hmac = IntegrityVerifier.ComputeHmac(key, data);

            // Tamper data
            byte[] tamperedData = Encoding.UTF8.GetBytes("Tampered data");
            Assert.False(IntegrityVerifier.VerifyHmac(key, tamperedData, hmac));
        }

        [Fact]
        public void VerifyHmac_WrongKey_Fails()
        {
            byte[] key1 = Encoding.UTF8.GetBytes("correct_key_12345678901234567890");
            byte[] key2 = Encoding.UTF8.GetBytes("wrong___key_12345678901234567890");
            byte[] data = Encoding.UTF8.GetBytes("Test data");

            byte[] hmac = IntegrityVerifier.ComputeHmac(key1, data);
            Assert.False(IntegrityVerifier.VerifyHmac(key2, data, hmac));
        }
    }

    /// <summary>
    /// PayloadBuilder unit tests.
    /// </summary>
    public class PayloadBuilderTests
    {
        [Fact]
        public void BuildAndParse_RoundTrip()
        {
            string password = "TestPassword123!";
            byte[] plaintext = Encoding.UTF8.GetBytes("KARLS payload round trip test");

            byte[] structured = PayloadBuilder.Build(password, plaintext);
            byte[] recovered = PayloadBuilder.Parse(password, structured);

            Assert.Equal(plaintext, recovered);
        }

        [Fact]
        public void Build_ContainsMagicSignature()
        {
            byte[] payload = PayloadBuilder.Build("pass", new byte[] { 1, 2, 3 });

            // First 5 bytes should be "KARLS"
            Assert.Equal((byte)'K', payload[0]);
            Assert.Equal((byte)'A', payload[1]);
            Assert.Equal((byte)'R', payload[2]);
            Assert.Equal((byte)'L', payload[3]);
            Assert.Equal((byte)'S', payload[4]);
        }

        [Fact]
        public void Build_ContainsCorrectVersion()
        {
            byte[] payload = PayloadBuilder.Build("pass", new byte[] { 1, 2, 3 });
            Assert.Equal(PayloadBuilder.CurrentVersion, payload[5]);
        }

        [Fact]
        public void Parse_WrongPassword_ThrowsException()
        {
            byte[] structured = PayloadBuilder.Build("correct", new byte[] { 1, 2, 3 });

            // Wrong password fails integrity check
            Assert.ThrowsAny<Exception>(() => PayloadBuilder.Parse("wrong", structured));
        }

        [Fact]
        public void Parse_TamperedPayload_ThrowsException()
        {
            byte[] structured = PayloadBuilder.Build("pass", new byte[] { 1, 2, 3 });

            // Tamper one byte
            structured[structured.Length / 2] ^= 0xFF;

            Assert.ThrowsAny<Exception>(() => PayloadBuilder.Parse("pass", structured));
        }

        [Fact]
        public void Parse_TooShortPayload_ThrowsException()
        {
            Assert.Throws<ArgumentException>(() =>
                PayloadBuilder.Parse("pass", new byte[10]));
        }

        [Fact]
        public void CalculatePayloadSize_CorrectValue()
        {
            int size = PayloadBuilder.CalculatePayloadSize(100);
            Assert.Equal(PayloadBuilder.FixedOverhead + 100, size);
        }

        [Fact]
        public void BuildAndParse_UnicodeText_RoundTrip()
        {
            string password = "UnicodePassword123";
            byte[] plaintext = Encoding.UTF8.GetBytes("Enterprise Steganography Security Verification — UTF8 Multilingual Support.");

            byte[] structured = PayloadBuilder.Build(password, plaintext);
            byte[] recovered = PayloadBuilder.Parse(password, structured);

            Assert.Equal(plaintext, recovered);
        }
    }
}
