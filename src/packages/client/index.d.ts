// What a page can import besides TypeScript. Add "types": ["@pageside/client"] in tsconfig.json.

declare module '*.module.css' {
  /** The names of the classes, each made unique for the file. */
  const classes: { readonly [name: string]: string }
  export default classes
}

declare module '*.css' {}

declare module '*.avif' { const url: string; export default url }
declare module '*.gif' { const url: string; export default url }
declare module '*.jpeg' { const url: string; export default url }
declare module '*.jpg' { const url: string; export default url }
declare module '*.png' { const url: string; export default url }
declare module '*.svg' { const url: string; export default url }
declare module '*.webp' { const url: string; export default url }
declare module '*.woff2' { const url: string; export default url }

declare var process: {
  env: {
    /** Is `'production'` in a published app, and what is only for development is left out of it. */
    readonly NODE_ENV: 'development' | 'production'
  }
}
