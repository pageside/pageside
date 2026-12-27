// What a page can import besides TypeScript. Add "types": ["@pageside/client"] in tsconfig.json.

declare module '*.module.css' {
  /** The names of the classes, each made unique for the file. */
  const classes: { readonly [name: string]: string }
  export default classes
}
declare module '*.module.scss' { const classes: { readonly [name: string]: string }; export default classes }
declare module '*.module.sass' { const classes: { readonly [name: string]: string }; export default classes }

declare module '*.css' {}
declare module '*.scss' {}
declare module '*.sass' {}

declare module '*.avif' { const url: string; export default url }
declare module '*.gif' { const url: string; export default url }
declare module '*.jpeg' { const url: string; export default url }
declare module '*.jpg' { const url: string; export default url }
declare module '*.png' { const url: string; export default url }
declare module '*.svg' { const url: string; export default url }
declare module '*.webp' { const url: string; export default url }
declare module '*.woff2' { const url: string; export default url }

/** What is in the file. */
declare module '*?raw' { const text: string; export default text }
/** Where the browser finds the file. */
declare module '*?url' { const url: string; export default url }
/** The file as an address of its own, `data:…`. For CSS it is the text. */
declare module '*?inline' { const content: string; export default content }

interface ImportMetaEnv {
  /** Is false in a published app, and what is only for development is left out of it. */
  readonly DEV: boolean
  readonly PROD: boolean
  readonly MODE: 'development' | 'production'
  /** Whether the page is being rendered on the server. */
  readonly SSR: boolean
  readonly BASE_URL: string
  /** From the file .env. Everyone who opens the page can read them. */
  readonly [name: `VITE_${string}`]: string | undefined
}

interface ImportMeta {
  readonly env: ImportMetaEnv
  /** Imports all files that fit a pattern, such as `./pages/*.tsx`. The arguments have to be written out where it is called. */
  glob<T = unknown>(patterns: string | string[], options: { eager: true; import?: string; query?: string }): Record<string, T>
  glob<T = unknown>(patterns: string | string[], options?: { eager?: false; import?: string; query?: string }): Record<string, () => Promise<T>>
}

declare var process: {
  env: {
    /** Is `'production'` in a published app, and what is only for development is left out of it. */
    readonly NODE_ENV: 'development' | 'production'
  }
}
