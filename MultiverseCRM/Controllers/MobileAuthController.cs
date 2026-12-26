using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using MultiverseCRM.Data;
using MultiverseCRM.Services;
using MultiverseCRM.Models.Mobile;
using MultiverseCRM.Mobile.Models;

namespace MultiverseCRM.Controllers
{
    [ApiController]
    [Route("api/mobile/auth")]
    public class MobileAuthController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ITenantProvider _tenant;
        private readonly IConfiguration _configuration;

        public MobileAuthController(
            AppDbContext context,
            ITenantProvider tenant,
            IConfiguration configuration)
        {
            _context = context;
            _tenant = tenant;
            _configuration = configuration;
        }

        [AllowAnonymous]
        [HttpGet("test")]
        public IActionResult Test()
        {
            return Ok(new
            {
                success = true,
                message = "MultiverseCRM Mobile API is working!"
            });
        }

        [AllowAnonymous]
        [HttpPost("login")]
        public async Task<IActionResult> Login(
            [FromBody] MobileLoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.CompanyName) ||
                string.IsNullOrWhiteSpace(request.Username) ||
                string.IsNullOrWhiteSpace(request.Password))
            {
                return BadRequest(new
                {
                    success = false,
                    message = "All fields are required."
                });
            }

            // 1. Find active tenant
            var company = request.CompanyName.Trim().ToLowerInvariant();

            var tenant = await _context.Tenants
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(t =>
                    t.Subdomain == company && t.IsActive);

            if (tenant == null)
            {
                return Unauthorized(new
                {
                    success = false,
                    message = "Company not found."
                });
            }

            // 2. Set current tenant
            _tenant.SetTenant(tenant.Id, tenant.Subdomain);

            // 3. Find active user
            var username = request.Username.Trim();

            var user = await _context.Users
                .IgnoreQueryFilters()
                .Include(u => u.Role)
                .FirstOrDefaultAsync(u =>
                    u.TenantId == tenant.Id &&
                    u.Username == username &&
                    u.IsActive);

            // TEMPORARY: Matches your current web login comparison.
            // Replace with proper password-hash verification before production.
            if (user == null || user.PasswordHash != request.Password)
            {
                return Unauthorized(new
                {
                    success = false,
                    message = "Invalid username or password."
                });
            }

            // 4. Prepare role and data scope
            var roleName = user.Role?.Name ?? "User";

            int hierarchyLevel;

            if (string.Equals(
                roleName, "Admin",
                StringComparison.OrdinalIgnoreCase))
            {
                hierarchyLevel = 1;
            }
            else if (user.Role?.Level > 0)
            {
                hierarchyLevel = user.Role.Level;
            }
            else
            {
                hierarchyLevel =
                    RoleTemplates.Templates.TryGetValue(roleName, out var tpl)
                    ? tpl.Level
                    : 3;
            }

            var dataScope = !string.IsNullOrWhiteSpace(user.Role?.DataScope)
                ? user.Role!.DataScope
                : (RoleTemplates.Templates.TryGetValue(roleName, out var tpl2)
                    ? tpl2.DataScope
                    : "Own");

            if (string.Equals(
                roleName, "Admin",
                StringComparison.OrdinalIgnoreCase))
            {
                dataScope = "All";
            }

            // 5. Generate JWT claims
            var claims = new List<Claim>
            {
                new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new(JwtRegisteredClaimNames.UniqueName, user.Username),
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Name, user.Username),
                new(ClaimTypes.Role, roleName),

                new("UserId", user.Id.ToString()),
                new("FullName", user.FullName ?? ""),
                new("TenantId", user.TenantId.ToString()),
                new("TenantName", tenant.Name ?? ""),
                new("CompanyName", tenant.Name ?? ""),
                new("IsSuperAdmin", user.IsSuperAdmin.ToString().ToLower()),
                new("HierarchyLevel", hierarchyLevel.ToString()),
                new("DataScope", dataScope)
            };

            // 6. Add role permissions
            if (!user.IsSuperAdmin && user.RoleId != null)
            {
                var permissions = await _context.RolePermissions
                    .Where(rp => rp.RoleId == user.RoleId)
                    .Select(rp => rp.Permission.Key)
                    .ToListAsync();

                foreach (var permission in permissions)
                {
                    claims.Add(new Claim("permission", permission));
                }
            }

            // 7. Create token
            var jwtSettings = _configuration.GetSection("JwtSettings");

            var secretKey = jwtSettings["SecretKey"]
                ?? throw new InvalidOperationException(
                    "JWT SecretKey is missing.");

            var key = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(secretKey));

            var credentials = new SigningCredentials(
                key, SecurityAlgorithms.HmacSha256);

            var expiryMinutes = int.TryParse(
                jwtSettings["ExpiryMinutes"], out var minutes)
                ? minutes
                : 60;

            var token = new JwtSecurityToken(
                issuer: jwtSettings["Issuer"],
                audience: jwtSettings["Audience"],
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(expiryMinutes),
                signingCredentials: credentials
            );

            var tokenString = new JwtSecurityTokenHandler()
                .WriteToken(token);

            // 8. Update last login
            user.LastLoginAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            // 9. Return mobile response
            return Ok(new MobileLoginResponse
            {
                Success = true,
                Message = "Login successful.",
                Token = tokenString,
                UserId = user.Id,
                TenantId = user.TenantId,
                FullName = user.FullName ?? "",
                Username = user.Username,
                Email = user.Email ?? "",
                Role = roleName
            });
        }
    }
}