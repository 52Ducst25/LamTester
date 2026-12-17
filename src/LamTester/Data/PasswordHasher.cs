using System;
using System.Security.Cryptography;

namespace LamTester.Data
{
    /// <summary>Băm mật khẩu bằng PBKDF2 (Rfc2898DeriveBytes) + salt ngẫu nhiên. Không lưu mật khẩu thô.</summary>
    public static class PasswordHasher
    {
        private const int Iterations = 100000;
        private const int SaltBytes = 16;
        private const int HashBytes = 32;

        public static void Hash(string password, out string hash, out string salt)
        {
            var s = new byte[SaltBytes];
            using (var rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(s);
            }
            salt = Convert.ToBase64String(s);
            hash = Compute(password, s);
        }

        /// <summary>Băm với salt cho trước (chỉ dùng cho mật khẩu mặc định của tài khoản Admin có sẵn – xem UserRepo.EnsureBuiltInAdmin).</summary>
        public static string HashWithSalt(string password, string salt)
        {
            return Compute(password, Convert.FromBase64String(salt));
        }

        public static bool Verify(string password, string hash, string salt)
        {
            if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(salt)) return false;
            byte[] s;
            try { s = Convert.FromBase64String(salt); }
            catch (FormatException) { return false; }
            return SlowEquals(Compute(password ?? "", s), hash);
        }

        private static string Compute(string password, byte[] salt)
        {
            using (var kdf = new Rfc2898DeriveBytes(password, salt, Iterations))
            {
                return Convert.ToBase64String(kdf.GetBytes(HashBytes));
            }
        }

        private static bool SlowEquals(string a, string b)
        {
            int diff = a.Length ^ b.Length;
            for (int i = 0; i < a.Length && i < b.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }
}
