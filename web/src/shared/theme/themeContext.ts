/** Theme React Context：在全局 providers 中提供 theme 与切换能力。 */
import {createContext} from 'react'

import type {Theme} from './theme'

export type ThemeContextValue = {
    theme: Theme
    setTheme: (theme: Theme) => void
    toggleTheme: () => void
}

export const ThemeContext = createContext<ThemeContextValue | null>(null)
