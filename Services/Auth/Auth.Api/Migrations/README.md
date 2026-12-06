Міграції Identity генеруються командою (з кореня репозиторію):

    dotnet ef migrations add InitialIdentity --project Services/Auth/Auth.Api --context ApplicationDbContext --output-dir Migrations

Вони створюють AspNetUsers, AspNetRoles, AspNetUserRoles, AspNetUserClaims, AspNetUserLogins, AspNetUserTokens,
AspNetRoleClaims і RefreshTokens. Застосовує їх IdentitySeeder при старті сервісу.
