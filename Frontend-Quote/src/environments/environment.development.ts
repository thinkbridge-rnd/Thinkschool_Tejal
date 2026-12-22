// Development settings (ng serve). '/api' is forwarded to the Day3/Piece2 backend
// by proxy.conf.json, so the browser never makes a cross-origin call and the
// backend needs no CORS policy.
export const environment = {
  production: false,
  apiBaseUrl: '/api',
};
