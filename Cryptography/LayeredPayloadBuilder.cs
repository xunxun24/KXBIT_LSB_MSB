using System;
using System.IO;
using System.Text;

namespace FypKarls.Cryptography
{
    /// <summary>Result of multi-tier RBAC decryption across Employee, Manager, Admin, or Master keys.</summary>
    public class MultiTierResult
    {
        public bool Success { get; set; }
        public string Tier { get; set; } = "None"; // Matched clearance level label
        public string EmployeeData { get; set; } = "";
        public string ManagerData { get; set; } = "";
        public string AdminData { get; set; } = "";
        public byte[]? AdminLogoBytes { get; set; }
        public string ErrorMessage { get; set; } = "";
    }

    /// <summary>Constructs and decrypts hierarchical AES-256-GCM/HMAC-SHA256 role-based payloads.</summary>
    public static class LayeredPayloadBuilder
    {
        public static readonly byte[] MultiTierMagic = Encoding.ASCII.GetBytes("KRLS_TIER"); // 9-byte container signature

        /// <summary>Wraps plaintext inside a PBKDF2 + AES-256-GCM envelope [saltLen|salt|nonce|tag|ciphertext].</summary>
        private static byte[] EncryptEnvelope(byte[] plaintext, string password, string saltContext)
        {
            byte[] salt = KeyDerivation.GenerateSalt(16);
            byte[] key = KeyDerivation.DeriveKey(password, salt);
            var (cipher, nonce, tag) = PayloadEncryptor.Encrypt(plaintext, key);

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write((byte)salt.Length);
            bw.Write(salt);
            bw.Write(nonce); // 12 bytes
            bw.Write(tag);   // 16 bytes
            bw.Write(cipher);
            return ms.ToArray();
        }

        /// <summary>Unpacks salt, nonce, and GCM tag from an envelope and decrypts/authenticates with password.</summary>
        private static byte[] DecryptEnvelope(byte[] envelope, string password)
        {
            if (envelope == null || envelope.Length < 1 + 16 + 12 + 16)
                throw new InvalidOperationException("Invalid encrypted envelope.");

            using var ms = new MemoryStream(envelope);
            using var br = new BinaryReader(ms);
            byte saltLen = br.ReadByte();
            byte[] salt = br.ReadBytes(saltLen);
            byte[] nonce = br.ReadBytes(PayloadEncryptor.NonceLength);
            byte[] tag = br.ReadBytes(PayloadEncryptor.TagLength);
            byte[] cipher = br.ReadBytes((int)(ms.Length - ms.Position));

            byte[] key = KeyDerivation.DeriveKey(password, salt);
            return PayloadEncryptor.Decrypt(cipher, key, nonce, tag);
        }

        /// <summary>
        /// Builds a combined layered payload containing encrypted tiers for Master, Admin, Manager, and Employee.
        /// </summary>
        public static byte[] BuildMultiTier(
            string employeePass, string employeeText,
            string managerPass, string managerText,
            string adminPass, string adminText, byte[]? adminLogoBytes)
        {
            return BuildMultiTier(null, employeePass, employeeText, managerPass, managerText, adminPass, adminText, adminLogoBytes);
        }

        /// <summary>Builds a Version 4 multi-tier binary container signed with HMAC-SHA256.</summary>
        public static byte[] BuildMultiTier(
            string? masterPass,
            string employeePass, string employeeText,
            string managerPass, string managerText,
            string adminPass, string adminText, byte[]? adminLogoBytes)
        {
            if (string.IsNullOrEmpty(employeePass)) throw new ArgumentException("Employee password cannot be empty", nameof(employeePass));
            if (string.IsNullOrEmpty(managerPass)) throw new ArgumentException("Manager password cannot be empty", nameof(managerPass));
            if (string.IsNullOrEmpty(adminPass)) throw new ArgumentException("Admin password cannot be empty", nameof(adminPass));

            // Tier 1 (Employee): Contains Employee Data only
            byte[] empBytes = Encoding.UTF8.GetBytes(employeeText ?? "");
            byte[] empEncrypted = EncryptEnvelope(empBytes, employeePass, "EMP");

            // Tier 2 (Manager): Contains Manager Data + Employee Data
            byte[] mgrPlain;
            using (var msMgr = new MemoryStream())
            using (var bwMgr = new BinaryWriter(msMgr))
            {
                bwMgr.Write(managerText ?? "");
                bwMgr.Write(employeeText ?? "");
                mgrPlain = msMgr.ToArray();
            }
            byte[] mgrEncrypted = EncryptEnvelope(mgrPlain, managerPass, "MGR");

            // Tier 3 (Admin): Contains Admin Data + Manager Data + Employee Data + Logo
            byte[] admLogo = adminLogoBytes ?? Array.Empty<byte>();
            byte[] admPlain;
            using (var msAdm = new MemoryStream())
            using (var bwAdm = new BinaryWriter(msAdm))
            {
                bwAdm.Write(adminText ?? "");
                bwAdm.Write(managerText ?? "");
                bwAdm.Write(employeeText ?? "");
                bwAdm.Write((uint)admLogo.Length);
                if (admLogo.Length > 0) bwAdm.Write(admLogo);
                admPlain = msAdm.ToArray();
            }
            byte[] admEncrypted = EncryptEnvelope(admPlain, adminPass, "ADM");

            // Optional Tier 0 (DRM Master Key): Full access
            byte[] mstEncrypted = !string.IsNullOrEmpty(masterPass) 
                ? EncryptEnvelope(admPlain, masterPass, "MST") 
                : Array.Empty<byte>();

            // Assemble Container
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            bw.Write(MultiTierMagic); // 9 bytes
            bw.Write((byte)0x04);     // Version 4 (Hierarchical + Master)

            bw.Write((uint)mstEncrypted.Length);
            if (mstEncrypted.Length > 0) bw.Write(mstEncrypted);

            bw.Write((uint)empEncrypted.Length);
            bw.Write(empEncrypted);

            bw.Write((uint)mgrEncrypted.Length);
            bw.Write(mgrEncrypted);

            bw.Write((uint)admEncrypted.Length);
            bw.Write(admEncrypted);

            // Sign total with HMAC
            byte[] fullContent = ms.ToArray();
            string combinedKeys = (masterPass ?? "") + employeePass + managerPass + adminPass;
            byte[] hmacKey = KeyDerivation.DeriveKey(combinedKeys, Encoding.UTF8.GetBytes("KARLS_TIER_SALT"));
            byte[] hmac = IntegrityVerifier.ComputeHmac(fullContent, hmacKey);

            bw.Write(hmac); // 32 bytes
            return ms.ToArray();
        }

        /// <summary>
        /// Decrypts the layered payload with the provided key, attempting Master, Admin, Manager, and Employee tiers.
        /// </summary>
        public static MultiTierResult DecryptMultiTier(byte[] payloadBytes, string candidatePassword)
        {
            if (payloadBytes == null || payloadBytes.Length < 30)
            {
                return new MultiTierResult { Success = false, ErrorMessage = "Payload too short or invalid." };
            }

            try
            {
                using var ms = new MemoryStream(payloadBytes);
                using var br = new BinaryReader(ms);

                byte[] magic = br.ReadBytes(MultiTierMagic.Length);
                for (int i = 0; i < MultiTierMagic.Length; i++)
                {
                    if (magic[i] != MultiTierMagic[i])
                    {
                        return new MultiTierResult { Success = false, ErrorMessage = "Invalid Multi-Tier magic header." };
                    }
                }

                byte version = br.ReadByte();

                byte[] mstEncrypted = Array.Empty<byte>();
                if (version >= 0x04)
                {
                    uint mstLen = br.ReadUInt32();
                    if (mstLen > 0) mstEncrypted = br.ReadBytes((int)mstLen);
                }

                uint empLen = br.ReadUInt32();
                byte[] empEncrypted = br.ReadBytes((int)empLen);

                uint mgrLen = br.ReadUInt32();
                byte[] mgrEncrypted = br.ReadBytes((int)mgrLen);

                uint admLen = br.ReadUInt32();
                byte[] admEncrypted = br.ReadBytes((int)admLen);

                // Attempt 0: Try Master Key (if version >= 4)
                if (mstEncrypted.Length > 0)
                {
                    try
                    {
                        byte[] mstPlain = DecryptEnvelope(mstEncrypted, candidatePassword);
                        using var msMst = new MemoryStream(mstPlain);
                        using var brMst = new BinaryReader(msMst);

                        string admText = brMst.ReadString();
                        string mgrText = brMst.ReadString();
                        string empText = brMst.ReadString();
                        uint logoLen = brMst.ReadUInt32();
                        byte[] logoBytes = logoLen > 0 ? brMst.ReadBytes((int)logoLen) : Array.Empty<byte>();

                        return new MultiTierResult
                        {
                            Success = true,
                            Tier = "DRM Master Key (Enterprise Full Clearance)",
                            AdminData = admText,
                            ManagerData = mgrText,
                            EmployeeData = empText,
                            AdminLogoBytes = logoBytes.Length > 0 ? logoBytes : null
                        };
                    }
                    catch { }
                }

                // Attempt 1: Try Admin Tier
                try
                {
                    byte[] admPlain = DecryptEnvelope(admEncrypted, candidatePassword);
                    using var msAdm = new MemoryStream(admPlain);
                    using var brAdm = new BinaryReader(msAdm);

                    if (version >= 0x04)
                    {
                        string admText = brAdm.ReadString();
                        string mgrText = brAdm.ReadString();
                        string empText = brAdm.ReadString();
                        uint logoLen = brAdm.ReadUInt32();
                        byte[] logoBytes = logoLen > 0 ? brAdm.ReadBytes((int)logoLen) : Array.Empty<byte>();

                        return new MultiTierResult
                        {
                            Success = true,
                            Tier = "Admin (Level 3 - Master Clearance)",
                            AdminData = admText,
                            ManagerData = mgrText,
                            EmployeeData = empText,
                            AdminLogoBytes = logoBytes.Length > 0 ? logoBytes : null
                        };
                    }
                    else
                    {
                        uint textLen = brAdm.ReadUInt32();
                        byte[] textBytes = brAdm.ReadBytes((int)textLen);
                        uint logoLen = brAdm.ReadUInt32();
                        byte[] logoBytes = logoLen > 0 ? brAdm.ReadBytes((int)logoLen) : Array.Empty<byte>();
                        string admText = Encoding.UTF8.GetString(textBytes);

                        return new MultiTierResult
                        {
                            Success = true,
                            Tier = "Admin (Level 3 - Master Clearance)",
                            AdminData = admText,
                            AdminLogoBytes = logoBytes.Length > 0 ? logoBytes : null
                        };
                    }
                }
                catch { }

                // Attempt 2: Try Manager Tier
                try
                {
                    byte[] mgrPlain = DecryptEnvelope(mgrEncrypted, candidatePassword);
                    if (version >= 0x04)
                    {
                        using var msMgr = new MemoryStream(mgrPlain);
                        using var brMgr = new BinaryReader(msMgr);
                        string mgrText = brMgr.ReadString();
                        string empText = brMgr.ReadString();

                        return new MultiTierResult
                        {
                            Success = true,
                            Tier = "Manager (Level 2 - Confidential Clearance)",
                            ManagerData = mgrText,
                            EmployeeData = empText
                        };
                    }
                    else
                    {
                        string mgrText = Encoding.UTF8.GetString(mgrPlain);
                        return new MultiTierResult
                        {
                            Success = true,
                            Tier = "Manager (Level 2 - Confidential Clearance)",
                            ManagerData = mgrText
                        };
                    }
                }
                catch { }

                // Attempt 3: Try Employee Tier
                try
                {
                    byte[] empPlain = DecryptEnvelope(empEncrypted, candidatePassword);
                    string empText = Encoding.UTF8.GetString(empPlain);

                    return new MultiTierResult
                    {
                        Success = true,
                        Tier = "Employee (Level 1 - Basic Clearance)",
                        EmployeeData = empText
                    };
                }
                catch { }

                return new MultiTierResult
                {
                    Success = false,
                    ErrorMessage = "Authentication failed. The provided password did not match Master, Employee, Manager, or Admin keys."
                };
            }
            catch (Exception ex)
            {
                return new MultiTierResult
                {
                    Success = false,
                    ErrorMessage = "Failed to parse multi-tier payload: " + ex.Message
                };
            }
        }
    }
}
