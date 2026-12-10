import type { WorkWeaveEnvironment } from './environment.types';

export const environment: WorkWeaveEnvironment = {
  production: false,
  apiBaseUrl:
    (typeof window !== 'undefined' && window.__WORKWEAVE_API_BASE_URL__) ||
    'http://localhost:5124'
};
