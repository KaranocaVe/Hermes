/** ThemeProvider 测试：验证默认主题与切换行为。 */
import {render, screen, waitFor} from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import {afterEach, expect, test} from 'vitest'

import {ThemeProvider} from '@/shared/theme/ThemeProvider'
import {clearStoredTheme, persistTheme, readStoredTheme} from '@/shared/theme/theme'
import {useTheme} from '@/shared/theme/useTheme'

function ThemeToggleTest() {
    const {theme, toggleTheme} = useTheme()
    return (
        <button type="button" onClick={toggleTheme}>
            {theme}
        </button>
    )
}

afterEach(() => {
    document.documentElement.classList.remove('dark')
    delete document.documentElement.dataset.theme
    clearStoredTheme()
})

test('ThemeProvider applies theme and persists on toggle', async () => {
    persistTheme('dark')

    render(
        <ThemeProvider>
            <ThemeToggleTest/>
        </ThemeProvider>,
    )

    await waitFor(() => {
        expect(document.documentElement.classList.contains('dark')).toBe(true)
        expect(document.documentElement.dataset.theme).toBe('dark')
        expect(readStoredTheme()).toBe('dark')
    })

    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', {name: 'dark'}))

    await waitFor(() => {
        expect(document.documentElement.classList.contains('dark')).toBe(false)
        expect(document.documentElement.dataset.theme).toBe('light')
        expect(readStoredTheme()).toBe('light')
    })
})
