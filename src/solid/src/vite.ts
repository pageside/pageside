import { pageside as core } from '@pageside/core/vite'
import type { PluginOption } from 'vite'
import solid from 'vite-plugin-solid'

/** Builds the app's Solid pages. Solid's own plugin is included, because it must be set up for hydration. */
export const pageside = (): PluginOption => [solid({ ssr: true }), core('@pageside/solid', ['solid-js', '@solidjs/meta'])]
