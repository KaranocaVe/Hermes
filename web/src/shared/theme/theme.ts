/** 主题工具：读取/持久化主题，并同步到 document。 */
export type Theme = 'dark' | 'light'

export const THEME_STORAGE_KEY = 'theme'

type StorageLike = {
    getItem: (key: string) => string | null
    setItem: (key: string, value: string) => void
    removeItem: (key: string) => void
}

const memoryStorage = new Map<string, string>()

function getStorageLike(): StorageLike | null {
    if (typeof window === 'undefined') return null
    const candidate: unknown = window.localStorage
    if (!candidate) return null
    const maybe = candidate as { getItem?: unknown; setItem?: unknown; removeItem?: unknown }
    if (typeof maybe.getItem !== 'function') return null
    if (typeof maybe.setItem !== 'function') return null
    if (typeof maybe.removeItem !== 'function') return null
    return candidate as StorageLike
}

export function normalizeTheme(value: unknown): Theme | null {
    if (value === 'dark' || value === 'light') return value
    return null
}

export function readStoredTheme(): Theme | null {
    const storage = getStorageLike()
    if (storage) {
        try {
            const stored = storage.getItem(THEME_STORAGE_KEY)
            const normalized = normalizeTheme(stored)
            if (normalized) return normalized
        } catch {
            // ignore
        }
    }

    return normalizeTheme(memoryStorage.get(THEME_STORAGE_KEY) ?? null)
}

export function getInitialTheme(): Theme {
    return readStoredTheme() ?? 'dark'
}

export function applyThemeToDocument(theme: Theme) {
    if (typeof document === 'undefined') return
    document.documentElement.classList.toggle('dark', theme === 'dark')
    document.documentElement.dataset.theme = theme
}

export function persistTheme(theme: Theme) {
    memoryStorage.set(THEME_STORAGE_KEY, theme)

    const storage = getStorageLike()
    if (!storage) return
    try {
        storage.setItem(THEME_STORAGE_KEY, theme)
    } catch {
        // ignore
    }
}

export function clearStoredTheme() {
    memoryStorage.delete(THEME_STORAGE_KEY)
    const storage = getStorageLike()
    if (!storage) return
    try {
        storage.removeItem(THEME_STORAGE_KEY)
    } catch {
        // ignore
    }
}
