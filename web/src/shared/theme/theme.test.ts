/** theme 工具函数的单元测试（storage fallback 等）。 */
import {afterEach, expect, test} from 'vitest'

import {
    applyThemeToDocument,
    clearStoredTheme,
    getInitialTheme,
    normalizeTheme,
    persistTheme,
    readStoredTheme,
} from '@/shared/theme/theme'

afterEach(() => {
    document.documentElement.classList.remove('dark')
    delete document.documentElement.dataset.theme
    clearStoredTheme()
})

test('normalizeTheme accepts light/dark only', () => {
    expect(normalizeTheme('dark')).toBe('dark')
    expect(normalizeTheme('light')).toBe('light')
    expect(normalizeTheme('system')).toBeNull()
    expect(normalizeTheme(null)).toBeNull()
})

test('getInitialTheme defaults to dark', () => {
    expect(getInitialTheme()).toBe('dark')
})

test('readStoredTheme reads localStorage', () => {
    persistTheme('light')
    expect(readStoredTheme()).toBe('light')
})

test('applyThemeToDocument toggles root class and data-theme', () => {
    applyThemeToDocument('dark')
    expect(document.documentElement.classList.contains('dark')).toBe(true)
    expect(document.documentElement.dataset.theme).toBe('dark')

    applyThemeToDocument('light')
    expect(document.documentElement.classList.contains('dark')).toBe(false)
    expect(document.documentElement.dataset.theme).toBe('light')
})
