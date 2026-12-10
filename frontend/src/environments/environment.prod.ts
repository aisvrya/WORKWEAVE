import type { WorkWeaveEnvironment } from './environment.types';

export const environment: WorkWeaveEnvironment = {
  production: true,
  apiBaseUrl:
    (typeof window !== 'undefined' && window.__WORKWEAVE_API_BASE_URL__) || ''
};
