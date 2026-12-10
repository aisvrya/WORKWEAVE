export interface WorkWeaveEnvironment {
  production: boolean;
  apiBaseUrl: string;
}

declare global {
  interface Window {
    __WORKWEAVE_API_BASE_URL__?: string;
  }
}
