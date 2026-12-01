using System;
using System.IO;
using System.Text;
using FypKarls.Cryptography;

namespace FypKarls.Steganography
{
    /// <summary>
    /// Structured Payload Builder.
    /// 
    /// Cryptographically packages user messages and optional watermark assets into an authenticated binary payload.
    /// 
    /// Binary Structure:
    /// ┌─────────────────────┬──────────┬───────────────────────────────────────────┐
    /// │ Field               │ Size     │ Description                               │
    /// ├─────────────────────┼──────────┼───────────────────────────────────────────┤
    /// │ Magic               │ 5 bytes  │ "KARLS" (0x4B 41 52 4C 53)               │
    /// │ Version             │ 1 byte   │ 0x01 (Single Text) / 0x02 (Dual Payload)  │
    /// │ Salt                │ 16 bytes │ PBKDF2 Salt                               │
    /// │ Nonce               │ 12 bytes │ AES-GCM Nonce                             │
    /// │ Tag                 │ 16 bytes │ AES-GCM Authentication Tag                │
    /// │ Payload Length       │ 4 bytes  │ Ciphertext length (uint32, little-endian) │
    /// │ Encrypted Payload   │ N bytes  │ AES-GCM Ciphertext                        │
    /// │ HMAC                │ 32 bytes │ HMAC-SHA256 (authenticates all preceding) │
    /// ├─────────────────────┼──────────┼───────────────────────────────────────────┤
    /// │ Fixed Header Overhead│ 86 bytes │                                           │
    /// └─────────────────────┴──────────┴───────────────────────────────────────────┘
    /// </summary>
    public static class PayloadBuilder
    {
        /// <summary>Magic signature bytes.</summary>
        public static readonly byte[] MagicSignature = Encoding.ASCII.GetBytes("KARLS");

        /// <summary>Version 1: Single text payload.</summary>
        public const byte CurrentVersion = 0x01;

        /// <summary>Version 2: Dual payload (Text + Logo Image).</summary>
        public const byte DualPayloadVersion = 0x02;

        /// <summary>Fixed header overhead: 5+1+16+12+16+4+32 = 86 bytes.</summary>
        public const int FixedOverhead = 86;

        /// <summary>
        /// Assembles and encrypts a structured steganographic payload.
        /// </summary>
        /// <param name="password">User passphrase.</param>
        /// <param name="plaintext">Plaintext message bytes.</param>
        /// <param name="logoBytes">Optional watermark logo image bytes.</param>
        /// <returns>Assembled and authenticated payload byte array.</returns>
        public static byte[] Build(string password, byte[] plaintext, byte[]? logoBytes = null)
        {
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("Password cannot be null or empty", nameof(password));
            if (plaintext == null || plaintext.Length == 0)
                throw new ArgumentException("Plaintext cannot be null or empty", nameof(plaintext));

            byte version;
            byte[] dataToEncrypt;

            if (logoBytes != null && logoBytes.Length > 0)
            {
                version = DualPayloadVersion;
                using var msData = new MemoryStream();
                using var writerData = new BinaryWriter(msData);
                writerData.Write((uint)plaintext.Length);
                writerData.Write(plaintext);
                writerData.Write((uint)logoBytes.Length);
                writerData.Write(logoBytes);
                writerData.Flush();
                dataToEncrypt = msData.ToArray();
            }
            else
            {
                version = CurrentVersion;
                dataToEncrypt = plaintext;
            }

            // Step 1: Generate cryptographic salt
            byte[] salt = KeyDerivation.GenerateSalt();

            // Step 2: Derive AES key via PBKDF2
            byte[] key = KeyDerivation.DeriveKey(password, salt);

            // Step 3: AES-GCM Authenticated Encryption
            var (ciphertext, nonce, tag) = PayloadEncryptor.Encrypt(dataToEncrypt, key);

            // Step 4: Assemble payload body without HMAC
            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);

            writer.Write(MagicSignature);                      // 5 bytes
            writer.Write(version);                             // 1 byte
            writer.Write(salt);                                 // 16 bytes
            writer.Write(nonce);                                // 12 bytes
            writer.Write(tag);                                  // 16 bytes
            writer.Write((uint)ciphertext.Length);              // 4 bytes
            writer.Write(ciphertext);                           // N bytes
            writer.Flush();

            byte[] payloadWithoutHmac = ms.ToArray();

            // Step 5: Compute HMAC-SHA256
            byte[] hmac = IntegrityVerifier.ComputeHmac(key, payloadWithoutHmac);

            // Step 6: Append HMAC
            byte[] fullPayload = new byte[payloadWithoutHmac.Length + hmac.Length];
            Buffer.BlockCopy(payloadWithoutHmac, 0, fullPayload, 0, payloadWithoutHmac.Length);
            Buffer.BlockCopy(hmac, 0, fullPayload, payloadWithoutHmac.Length, hmac.Length);

            return fullPayload;
        }

        /// <summary>
        /// Parses, authenticates, and decrypts a structured steganographic payload.
        /// </summary>
        /// <param name="password">User passphrase.</param>
        /// <param name="structuredPayload">Structured binary payload bytes.</param>
        /// <returns>Tuple containing (Plaintext, LogoBytes).</returns>
        public static (byte[] Plaintext, byte[]? LogoBytes) ParseDual(string password, byte[] structuredPayload)
        {
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("Password cannot be null or empty", nameof(password));
            if (structuredPayload == null || structuredPayload.Length < FixedOverhead)
                throw new ArgumentException(
                    $"Payload too short. Minimum size is {FixedOverhead} bytes, actual: {structuredPayload?.Length ?? 0} bytes",
                    nameof(structuredPayload));

            using var ms = new MemoryStream(structuredPayload);
            using var reader = new BinaryReader(ms);

            // Step 1: Validate Magic Signature
            byte[] magic = reader.ReadBytes(MagicSignature.Length);
            for (int i = 0; i < MagicSignature.Length; i++)
            {
                if (magic[i] != MagicSignature[i])
                    throw new InvalidDataException(
                        "Magic signature mismatch. This may not be a KARLS payload, or the password/ROI parameters are incorrect.");
            }

            // Step 2: Validate Version
            byte version = reader.ReadByte();
            if (version != CurrentVersion && version != DualPayloadVersion)
                throw new InvalidDataException(
                    $"Version mismatch. Expected 0x01 or 0x02, actual: {version}.");

            // Step 3: Extract structured fields
            byte[] salt = reader.ReadBytes(KeyDerivation.DefaultSaltLength);      // 16
            byte[] nonce = reader.ReadBytes(PayloadEncryptor.NonceLength);          // 12
            byte[] tag = reader.ReadBytes(PayloadEncryptor.TagLength);              // 16
            uint ciphertextLength = reader.ReadUInt32();                            // 4

            if (ciphertextLength > structuredPayload.Length)
                throw new InvalidDataException("Invalid payload length field. Data may be corrupted.");

            byte[] ciphertext = reader.ReadBytes((int)ciphertextLength);           // N

            // Step 4: Re-derive Key
            byte[] key = KeyDerivation.DeriveKey(password, salt);

            // Step 5: Verify HMAC Integrity
            int hmacStart = structuredPayload.Length - IntegrityVerifier.HmacLength;
            byte[] payloadWithoutHmac = new byte[hmacStart];
            Buffer.BlockCopy(structuredPayload, 0, payloadWithoutHmac, 0, hmacStart);

            byte[] storedHmac = new byte[IntegrityVerifier.HmacLength];
            Buffer.BlockCopy(structuredPayload, hmacStart, storedHmac, 0, IntegrityVerifier.HmacLength);

            if (!IntegrityVerifier.VerifyHmac(key, payloadWithoutHmac, storedHmac))
                throw new InvalidDataException(
                    "Integrity verification failed! Incorrect password, mismatched ROI, or corrupted data.");

            // Step 6: AES-GCM Decryption
            byte[] decryptedBytes = PayloadEncryptor.Decrypt(ciphertext, key, nonce, tag);

            if (version == DualPayloadVersion)
            {
                using var msDec = new MemoryStream(decryptedBytes);
                using var readerDec = new BinaryReader(msDec);

                uint textLen = readerDec.ReadUInt32();
                byte[] textBytes = readerDec.ReadBytes((int)textLen);

                uint logoLen = readerDec.ReadUInt32();
                byte[] logoBytes = readerDec.ReadBytes((int)logoLen);

                return (textBytes, logoBytes);
            }
            else
            {
                return (decryptedBytes, null);
            }
        }

        /// <summary>
        /// Parses structured payload and returns plaintext message.
        /// </summary>
        public static byte[] Parse(string password, byte[] structuredPayload)
        {
            var (plaintext, _) = ParseDual(password, structuredPayload);
            return plaintext;
        }

        /// <summary>
        /// Calculates total required payload size in bytes.
        /// </summary>
        public static int CalculatePayloadSize(int plaintextLength, int logoLength = 0)
        {
            if (logoLength > 0)
            {
                return FixedOverhead + 8 + plaintextLength + logoLength;
            }
            return FixedOverhead + plaintextLength;
        }
    }
}
