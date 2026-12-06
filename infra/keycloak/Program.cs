using Keycloak.Infra;
using Pulumi;

// Запуск: cd infra/keycloak && pulumi up
return await Deployment.RunAsync<KeycloakStack>();
