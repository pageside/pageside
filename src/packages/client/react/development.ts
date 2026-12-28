import { refresh } from './refresh.ts'
import * as browser from './browser.ts'
import { keepState } from '../development.ts'

export const { hydrate, hydrateIslands } = keepState(browser, refresh)
