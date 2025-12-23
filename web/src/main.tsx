/** 入口：抑制噪声 warn、应用主题，然后按需加载 bootstrap。 */
import 'maplibre-gl/dist/maplibre-gl.css'
import 'nprogress/nprogress.css'
import './index.css'

import {applyThemeToDocument, getInitialTheme} from '@/shared/theme/theme'

function stripAnsi(value: string) {
    return value.replace(/\u001b\[[0-9;]*m/g, '')
}

function shouldIgnoreConsoleWarn(message: string) {
    const plain = stripAnsi(message)
    if (
        plain.includes('[HeroUI]') &&
        (plain.includes('IMPORTANT!') ||
            plain.includes('You are using a') ||
            plain.includes('This version may contain') ||
            plain.includes('Use in production'))
    ) {
        return true
    }
    if (plain.includes('GL Driver Message') && plain.includes('ReadPixels')) return true
    return false
}

function patchConsoleWarn() {
    const originalWarn = console.warn.bind(console)
    console.warn = (...args: unknown[]) => {
        const first = args[0]
        if (typeof first === 'string' && shouldIgnoreConsoleWarn(first)) return
        originalWarn(...args)
    }
}

patchConsoleWarn()

applyThemeToDocument(getInitialTheme())

void import('./bootstrap')
