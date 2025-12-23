/** DbAdmin 工具函数：格式化、SQL 字面量生成等。 */
export function formatBytes(bytes: number) {
    if (!Number.isFinite(bytes) || bytes <= 0) return '0 B'
    const units = ['B', 'KB', 'MB', 'GB', 'TB'] as const
    let size = bytes
    let unitIndex = 0
    while (size >= 1024 && unitIndex < units.length - 1) {
        size /= 1024
        unitIndex += 1
    }
    const decimals = unitIndex === 0 ? 0 : size >= 10 ? 1 : 2
    return `${size.toFixed(decimals)} ${units[unitIndex]}`
}

export function escapeSqlString(value: string) {
    return value.replaceAll("'", "''")
}

export function toSqlLiteral(type: string, value: unknown): string {
    const t = type.toUpperCase()
    if (value === null || value === undefined) return 'NULL'

    if (t === 'BOOL') {
        if (typeof value === 'boolean') return value ? 'TRUE' : 'FALSE'
        const text = String(value).trim().toLowerCase()
        if (text === 'true' || text === '1') return 'TRUE'
        if (text === 'false' || text === '0') return 'FALSE'
        throw new Error('BOOL 只能为 TRUE/FALSE。')
    }

    if (t === 'STRING') {
        return `'${escapeSqlString(String(value))}'`
    }

    if (t === 'INT' || t === 'DATETIME') {
        const n = typeof value === 'number' ? value : Number(String(value).trim())
        if (!Number.isFinite(n) || !Number.isInteger(n)) throw new Error(`${t} 必须是整数。`)
        return String(n)
    }

    if (t === 'DOUBLE') {
        const n = typeof value === 'number' ? value : Number(String(value).trim())
        if (!Number.isFinite(n)) throw new Error('DOUBLE 必须是数字。')
        return String(n)
    }

    // fallback: best effort
    const n = typeof value === 'number' ? value : Number(String(value).trim())
    if (Number.isFinite(n)) return String(n)
    return `'${escapeSqlString(String(value))}'`
}
