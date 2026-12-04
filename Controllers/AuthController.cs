using System;
using Microsoft.AspNetCore.Mvc;
using FypKarls.Auth;
using FypKarls.Models;

namespace FypKarls.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly AuthService _authService;

        public AuthController(AuthService authService)
        {
            _authService = authService;
        }

        [HttpPost("login")]
        public IActionResult Login([FromBody] LoginRequestDto request)
        {
            var (success, token, user, error) = _authService.Login(request.EmailOrUsername, request.Password);
            if (!success)
            {
                return Ok(new AuthResponseDto
                {
                    Success = false,
                    ErrorMessage = error
                });
            }

            return Ok(new AuthResponseDto
            {
                Success = true,
                Token = token,
                UserId = user!.UserId,
                Username = user.Username,
                Email = user.Email,
                Role = user.Role.ToString(),
                Department = user.Department
            });
        }

        [HttpPost("register")]
        public IActionResult Register([FromBody] RegisterRequestDto request)
        {
            if (!Enum.TryParse<UserRole>(request.Role, true, out var role))
            {
                role = UserRole.Employee;
            }

            var (success, token, user, error) = _authService.Register(
                request.Username, request.Email, request.Password, role, request.Department);

            if (!success)
            {
                return Ok(new AuthResponseDto
                {
                    Success = false,
                    ErrorMessage = error
                });
            }

            return Ok(new AuthResponseDto
            {
                Success = true,
                Token = token,
                UserId = user!.UserId,
                Username = user.Username,
                Email = user.Email,
                Role = user.Role.ToString(),
                Department = user.Department
            });
        }

        [HttpGet("me")]
        public IActionResult GetCurrentUser([FromHeader(Name = "Authorization")] string? authHeader)
        {
            string token = "";
            if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                token = authHeader.Substring(7).Trim();
            }

            var user = _authService.ValidateToken(token);
            if (user == null)
            {
                return Ok(new { success = false, message = "Not authenticated" });
            }

            return Ok(new
            {
                success = true,
                userId = user.UserId,
                username = user.Username,
                email = user.Email,
                role = user.Role.ToString(),
                department = user.Department
            });
        }

        [HttpGet("users")]
        public IActionResult GetUsers()
        {
            var users = _authService.GetAllUsers();
            return Ok(new { success = true, users });
        }

        [HttpPost("logout")]
        public IActionResult Logout([FromHeader(Name = "Authorization")] string? authHeader)
        {
            string token = "";
            if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                token = authHeader.Substring(7).Trim();
            }

            _authService.Logout(token);
            return Ok(new { success = true, message = "Logged out successfully" });
        }

        [HttpPost("update-user")]
        public IActionResult UpdateUser([FromHeader(Name = "Authorization")] string? authHeader, [FromBody] UpdateUserRequestDto request)
        {
            string token = "";
            if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                token = authHeader.Substring(7).Trim();
            }

            var caller = _authService.ValidateToken(token);
            if (caller == null || caller.Role != UserRole.Admin)
            {
                return Ok(new { success = false, message = "Access Denied: Only Administrator (Admin role) can edit account information." });
            }

            if (!Enum.TryParse<UserRole>(request.Role, true, out var role))
            {
                role = UserRole.Employee;
            }

            var (success, error) = _authService.UpdateUser(
                request.UserId, request.Username, request.Email, role, request.Department, request.NewPassword);

            if (!success)
            {
                return Ok(new { success = false, message = error });
            }

            return Ok(new { success = true, message = $"Account '{request.Username}' (ID: {request.UserId}) updated successfully." });
        }

        [HttpPost("delete-user")]
        public IActionResult DeleteUser([FromHeader(Name = "Authorization")] string? authHeader, [FromBody] DeleteUserRequestDto request)
        {
            string token = "";
            if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                token = authHeader.Substring(7).Trim();
            }

            var caller = _authService.ValidateToken(token);
            if (caller == null || caller.Role != UserRole.Admin)
            {
                return Ok(new { success = false, message = "Access Denied: Only Administrator (Admin role) can delete accounts." });
            }

            var (success, error) = _authService.DeleteUser(request.UserId);
            return Ok(new { success, message = success ? "Account deleted successfully." : error });
        }
    }
}
