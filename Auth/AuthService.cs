using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using FypKarls.Cryptography;
using FypKarls.Models;

namespace FypKarls.Auth
{
    public class AuthService
    {
        private static readonly ConcurrentDictionary<string, User> _usersByEmail = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, User> _usersByToken = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, User> _usersById = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object _initLock = new();
        private static bool _seeded = false;
        private static int _nextUserId = 10004;

        public AuthService()
        {
            EnsureSeeded();
        }

        private void EnsureSeeded()
        {
            if (_seeded) return;
            lock (_initLock)
            {
                if (_seeded) return;

                SeedUser("10001", "admin@karls.io", "Admin User", "AdminPass123!", UserRole.Admin, "Security & Compliance");
                SeedUser("10002", "manager@karls.io", "Sarah Connor", "ManagerPass123!", UserRole.Manager, "Content Distribution");
                SeedUser("10003", "employee@karls.io", "John Doe", "EmployeePass123!", UserRole.Employee, "Media Operations");
                SeedUser("10004", "distributor@netflix.com", "Netflix Distribution", "DistPass123!", UserRole.Distributor, "Global OTT Partners");

                _seeded = true;
            }
        }

        private void SeedUser(string userId, string email, string username, string password, UserRole role, string department)
        {
            byte[] salt = KeyDerivation.GenerateSalt(16);
            string hash = HashPassword(password, salt);

            var user = new User
            {
                UserId = userId,
                Email = email,
                Username = username,
                PasswordHash = hash,
                Salt = salt,
                Role = role,
                Department = department,
                CreatedAt = DateTime.UtcNow
            };

            _usersByEmail[email] = user;
            _usersById[userId] = user;
        }

        public (bool Success, string Token, User? User, string ErrorMessage) Login(string emailOrUsername, string password)
        {
            if (string.IsNullOrWhiteSpace(emailOrUsername) || string.IsNullOrWhiteSpace(password))
            {
                return (false, "", null, "Email/Username and password are required.");
            }

            User? user = null;
            foreach (var u in _usersByEmail.Values)
            {
                if (string.Equals(u.Email, emailOrUsername, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u.Username, emailOrUsername, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u.UserId, emailOrUsername, StringComparison.OrdinalIgnoreCase))
                {
                    user = u;
                    break;
                }
            }

            if (user == null)
            {
                return (false, "", null, "User not found. Check credentials or register.");
            }

            string computedHash = HashPassword(password, user.Salt);
            if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(computedHash),
                Encoding.UTF8.GetBytes(user.PasswordHash)))
            {
                return (false, "", null, "Incorrect password.");
            }

            string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            _usersByToken[token] = user;

            return (true, token, user, "");
        }

        public (bool Success, string Token, User? User, string ErrorMessage) Register(
            string username, string email, string password, UserRole role, string department)
        {
            if (string.IsNullOrWhiteSpace(username)) return (false, "", null, "Username is required.");
            if (string.IsNullOrWhiteSpace(email)) return (false, "", null, "Email is required.");
            if (string.IsNullOrWhiteSpace(password) || password.Length < 6) return (false, "", null, "Password must be at least 6 characters.");

            username = username.Trim();
            email = email.Trim().ToLowerInvariant();
            department = string.IsNullOrWhiteSpace(department) ? "Media Operations" : department.Trim();

            if (_usersByEmail.ContainsKey(email))
            {
                return (false, "", null, $"Email address '{email}' is already registered.");
            }

            byte[] salt = KeyDerivation.GenerateSalt(16);
            string hash = HashPassword(password, salt);

            int assignedId = System.Threading.Interlocked.Increment(ref _nextUserId);
            string userIdStr = assignedId.ToString();

            var user = new User
            {
                UserId = userIdStr,
                Username = username,
                Email = email,
                PasswordHash = hash,
                Salt = salt,
                Role = role,
                Department = department,
                CreatedAt = DateTime.UtcNow
            };

            _usersByEmail[email] = user;
            _usersById[userIdStr] = user;

            string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            _usersByToken[token] = user;

            return (true, token, user, "");
        }

        public User? ValidateToken(string? token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            return _usersByToken.TryGetValue(token, out var user) ? user : null;
        }

        public User? GetUserByUserId(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return null;
            EnsureSeeded();
            return _usersById.TryGetValue(userId.Trim(), out var u) ? u : null;
        }

        public void Logout(string? token)
        {
            if (!string.IsNullOrWhiteSpace(token))
            {
                _usersByToken.TryRemove(token, out _);
            }
        }

        public List<UserDto> GetAllUsers()
        {
            EnsureSeeded();
            var list = new List<UserDto>();
            foreach (var u in _usersByEmail.Values)
            {
                list.Add(new UserDto
                {
                    UserId = u.UserId,
                    CustomerId = u.UserId,
                    Username = u.Username,
                    Email = u.Email,
                    Role = u.Role.ToString(),
                    Department = u.Department
                });
            }
            list.Sort((a, b) => string.Compare(a.UserId, b.UserId, StringComparison.Ordinal));
            return list;
        }

        public (bool Success, string ErrorMessage) UpdateUser(
            string userId, string newUsername, string newEmail, UserRole newRole, string newDepartment, string? newPassword)
        {
            if (string.IsNullOrWhiteSpace(userId)) return (false, "User ID is required.");
            if (string.IsNullOrWhiteSpace(newUsername)) return (false, "Username is required.");
            if (string.IsNullOrWhiteSpace(newEmail)) return (false, "Email is required.");

            EnsureSeeded();

            if (!_usersById.TryGetValue(userId.Trim(), out var user))
            {
                return (false, $"User with ID '{userId}' was not found.");
            }

            string sanitizedEmail = newEmail.Trim().ToLowerInvariant();
            if (!string.Equals(user.Email, sanitizedEmail, StringComparison.OrdinalIgnoreCase))
            {
                if (_usersByEmail.ContainsKey(sanitizedEmail))
                {
                    return (false, $"Email '{sanitizedEmail}' is already registered to another account.");
                }

                _usersByEmail.TryRemove(user.Email, out _);
                user.Email = sanitizedEmail;
                _usersByEmail[sanitizedEmail] = user;
            }

            user.Username = newUsername.Trim();
            user.Role = newRole;
            user.Department = string.IsNullOrWhiteSpace(newDepartment) ? "Media Operations" : newDepartment.Trim();

            if (!string.IsNullOrWhiteSpace(newPassword))
            {
                if (newPassword.Length < 6)
                {
                    return (false, "Password must be at least 6 characters.");
                }
                byte[] salt = KeyDerivation.GenerateSalt(16);
                user.Salt = salt;
                user.PasswordHash = HashPassword(newPassword, salt);
            }

            return (true, "");
        }

        public (bool Success, string ErrorMessage) DeleteUser(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return (false, "User ID is required.");
            EnsureSeeded();

            if (userId.Trim() == "10001")
            {
                return (false, "Primary Root Admin (10001) cannot be deleted.");
            }

            if (!_usersById.TryRemove(userId.Trim(), out var user))
            {
                return (false, $"User with ID '{userId}' was not found.");
            }

            _usersByEmail.TryRemove(user.Email, out _);
            return (true, "");
        }

        private static string HashPassword(string password, byte[] salt)
        {
            byte[] key = KeyDerivation.DeriveKey(password, salt, iterations: 50_000);
            return Convert.ToBase64String(key);
        }
    }
}
