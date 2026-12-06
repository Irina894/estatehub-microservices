namespace Auth.Api.Options;

public class JwtSettings
{
    public string Issuer { get; set; } = "estatehub-auth";
    public string Audience { get; set; } = "estatehub-api";
    public string SecretKey { get; set; } = default!;
    public int AccessTokenMinutes { get; set; } = 15;   // короткий lifetime: викрадений токен діє недовго
    public int RefreshTokenDays { get; set; } = 7;
}
