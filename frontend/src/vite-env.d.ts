/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** "true" shows the demo-account buttons on the sign-in page outside development. */
  readonly VITE_SHOW_DEMO_ACCOUNTS?: string
  /** The password the demo-account buttons fill in; must match the API's Seed:DemoPassword. */
  readonly VITE_DEMO_PASSWORD?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
