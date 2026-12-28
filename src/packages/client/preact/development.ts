// Tells what is wrong in the console, such as when the HTML isn't what the page expects.
import 'preact/debug'
import { refresh } from './refresh.ts'
import * as browser from './browser.ts'
import { keepState } from '../development.ts'

export const { hydrate, hydrateIslands } = keepState(browser, refresh)
