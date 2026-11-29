using System;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NUnit.Framework;
using System.IdentityModel.Tokens.Jwt;

namespace Ombi.Tests.Authentication
{
    /// <summary>
    /// #107: preserve tokens issued before the framework/package migration.
    /// Changing the issuer, audience or "Id" claim would silently sign out
    /// existing clients even when a .NET build and ordinary API tests pass.
    /// These tests cover the JWT contract, not the full HTTP auth middleware.
    /// </summary>
    [TestFixture]
    public sealed class JwtCompatibilityTests
    {
        private const string LegacyIssuer = "Ombi";
        private const string LegacyAudience = "Ombi";
        private const string LegacyUserId = "test-user-107";
        private static readonly SymmetricSecurityKey SigningKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes("reqestra-jwt-compatibility-regression-test-key-2026"));

        private static string CreateLegacyShapedToken()
        {
            var claims = new[]
            {
                new Claim(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub, "testuser"),
                new Claim("Id", LegacyUserId),
                new Claim("role", "User")
            };
            var token = new JwtSecurityToken(
                issuer: LegacyIssuer,
                audience: LegacyAudience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(15),
                signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256));
            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        private static TokenValidationParameters ValidParameters() => new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = SigningKey,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidIssuer = LegacyIssuer,
            ValidAudience = LegacyAudience,
            ClockSkew = TimeSpan.Zero
        };

        [Test]
        public void ClassicJwtHandler_PreservesOmbiIssuerAudienceAndIdClaim()
        {
            var principal = new JwtSecurityTokenHandler().ValidateToken(
                CreateLegacyShapedToken(), ValidParameters(), out var validatedToken);

            Assert.That(validatedToken.Issuer, Is.EqualTo(LegacyIssuer));
            Assert.That(principal.Claims.Any(c => c.Type == "Id" && c.Value == LegacyUserId), Is.True);
        }

        [Test]
        public async Task JsonWebTokenHandler_AcceptsLegacyShapedToken()
        {
            var result = await new JsonWebTokenHandler().ValidateTokenAsync(
                CreateLegacyShapedToken(), ValidParameters());

            Assert.That(result.IsValid, Is.True, result.Exception?.ToString());
            Assert.That(result.ClaimsIdentity?.Claims.Any(c => c.Type == "Id" && c.Value == LegacyUserId), Is.True);
        }

        [Test]
        public async Task JsonWebTokenHandler_RejectsWrongAudience()
        {
            var parameters = ValidParameters();
            parameters.ValidAudience = "NotReqestra";

            var result = await new JsonWebTokenHandler().ValidateTokenAsync(
                CreateLegacyShapedToken(), parameters);
            Assert.That(result.IsValid, Is.False);
        }
    }
}
