/** ThemeProvider：管理主题状态并提供给子树（可持久化）。 */
import {type ReactNode, useCallback, useEffect, useMemo, useState} from 'react'

import {ThemeContext} from './themeContext'
import {
    applyThemeToDocument,
    getInitialTheme,
    normalizeTheme,
    persistTheme,
    type Theme,
    THEME_STORAGE_KEY
} from './theme'

export function ThemeProvider({children}: { children: ReactNode }) {
    const [theme, setTheme] = useState<Theme>(() => getInitialTheme())

    useEffect(() => {
        applyThemeToDocument(theme)
        persistTheme(theme)
    }, [theme])

    useEffect(() => {
        const onStorage = (event: StorageEvent) => {
            if (event.key !== THEME_STORAGE_KEY) return
            const next = normalizeTheme(event.newValue) ?? 'dark'
            setTheme(next)
        }

        window.addEventListener('storage', onStorage)
        return () => window.removeEventListener('storage', onStorage)
    }, [])

    const toggleTheme = useCallback(() => {
        setTheme((current) => (current === 'dark' ? 'light' : 'dark'))
    }, [])

    const value = useMemo(
        () => ({
            theme,
            setTheme,
            toggleTheme,
        }),
        [theme, toggleTheme],
    )

    return <ThemeContext.Provider value={value}>{children}</ThemeContext.Provider>
}
