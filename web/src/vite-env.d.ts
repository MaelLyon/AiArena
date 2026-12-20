/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Address of the arena server when the app is not served by it (the Twitch extension). */
  readonly VITE_API_BASE?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
