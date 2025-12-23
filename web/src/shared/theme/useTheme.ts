/** useTheme hook：从 ThemeContext 获取 theme 与 toggle。 */
import {useContext} from 'react'

import {ThemeContext, type ThemeContextValue} from './themeContext'

export function useTheme(): ThemeContextValue {
    const ctx = useContext(ThemeContext)
    if (!ctx) throw new Error('useTheme must be used within ThemeProvider')
    return ctx
}
