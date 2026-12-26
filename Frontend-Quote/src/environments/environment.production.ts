// Production settings. The site (Azure Static Web Apps) calls the Azure Function proxy directly;
// the proxy allows the site's address through CORS. This address is public, not a secret.
export const environment = {
  production: true,
  apiBaseUrl: 'https://func-thinkschool-quotes-proxy.azurewebsites.net/api',
};
