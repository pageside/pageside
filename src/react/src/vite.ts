import { pageside as core } from '@pageside/core/vite'

/** Builds the app's React pages. Add it after the React plugin. */
export const pageside = () => core('@pageside/react', ['react', 'react-dom'], ['react-dom/client'])
