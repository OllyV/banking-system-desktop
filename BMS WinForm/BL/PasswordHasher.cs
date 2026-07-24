using System;
using System.Security.Cryptography;

namespace BMS_WinForm.BL
{
    /// <summary>
    /// Salted PBKDF2 (HMAC-SHA256) password hashing.
    /// This is the only place that knows the hashing scheme.
    /// Stored format: "iterations:base64(salt):base64(hash)".
    /// </summary>
    public static class PasswordHasher
    {
        private const int SaltSize = 16;        // 128-bit salt
        private const int HashSize = 32;        // 256-bit subkey
        private const int Iterations = 100000;

        // Produces "iterations:base64(salt):base64(hash)".
        public static string Hash(string password)
        {
            byte[] salt = new byte[SaltSize];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(salt);

            byte[] hash = Derive(password, salt, Iterations);
            return Iterations + ":" + Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(hash);
        }

        // Verifies a plaintext password against a stored "iterations:salt:hash" value.
        public static bool Verify(string password, string stored)
        {
            string[] parts = stored != null ? stored.Split(':') : null;
            if (parts == null || parts.Length != 3) return false;      // malformed / legacy plaintext

            int iterations;
            if (!int.TryParse(parts[0], out iterations)) return false;

            byte[] salt, expected;
            try
            {
                salt = Convert.FromBase64String(parts[1]);
                expected = Convert.FromBase64String(parts[2]);
            }
            catch (FormatException) { return false; }

            byte[] actual = Derive(password, salt, iterations);
            return FixedTimeEquals(actual, expected);
        }

        // True only for values already in our hash format — used by the migration guard.
        public static bool IsHashed(string stored)
        {
            return stored != null && stored.Split(':').Length == 3;
        }

        private static byte[] Derive(string password, byte[] salt, int iterations)
        {
            using (var pbkdf2 = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256))
                return pbkdf2.GetBytes(HashSize);
        }

        // .NET Framework 4.7.2 has no CryptographicOperations.FixedTimeEquals — provide one.
        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }
}
