using System;

namespace FypKarls.Auth
{
    public enum UserRole
    {
        Admin,
        Manager,
        Employee,
        Distributor
    }

    public class User
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string UserId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public byte[] Salt { get; set; } = Array.Empty<byte>();
        public UserRole Role { get; set; } = UserRole.Employee;
        public string Department { get; set; } = "Operations";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
