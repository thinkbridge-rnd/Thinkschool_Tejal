import { environment as development } from './environment.development';
import { environment as production } from './environment.production';

// ng test uses the development build, which replaces environment.ts, so both files are imported by name.
describe('API base URLs', () => {
  it('production calls the Azure Function proxy', () => {
    expect(production.production).toBe(true);
    expect(production.apiBaseUrl).toBe(
      'https://func-thinkschool-quotes-proxy.azurewebsites.net/api',
    );
  });

  it('development keeps the relative /api path for the dev proxy', () => {
    expect(development.apiBaseUrl).toBe('/api');
  });
});
