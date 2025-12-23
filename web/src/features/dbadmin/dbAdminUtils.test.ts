/** DbAdmin 工具函数测试（SQL 字面量与格式化等）。 */
import {expect, test} from 'vitest'

import {escapeSqlString, formatBytes, toSqlLiteral} from '@/features/dbadmin/dbAdminUtils'

test('formatBytes formats common sizes', () => {
    expect(formatBytes(0)).toBe('0 B')
    expect(formatBytes(1)).toBe('1 B')
    expect(formatBytes(1024)).toBe('1.00 KB')
    expect(formatBytes(10 * 1024)).toBe('10.0 KB')
    expect(formatBytes(1024 * 1024)).toBe('1.00 MB')
})

test('escapeSqlString escapes single quotes', () => {
    expect(escapeSqlString("a'b")).toBe("a''b")
})

test('toSqlLiteral builds STRING literal', () => {
    expect(toSqlLiteral('STRING', "a'b")).toBe("'a''b'")
})

test('toSqlLiteral builds numeric literals', () => {
    expect(toSqlLiteral('INT', '42')).toBe('42')
    expect(toSqlLiteral('DOUBLE', '1.5')).toBe('1.5')
    expect(toSqlLiteral('DATETIME', '1730000000000')).toBe('1730000000000')
})

test('toSqlLiteral builds BOOL literals', () => {
    expect(toSqlLiteral('BOOL', true)).toBe('TRUE')
    expect(toSqlLiteral('BOOL', '0')).toBe('FALSE')
    expect(() => toSqlLiteral('BOOL', 'maybe')).toThrow()
})

test('toSqlLiteral rejects invalid numbers', () => {
    expect(() => toSqlLiteral('INT', '1.2')).toThrow()
    expect(() => toSqlLiteral('DOUBLE', 'nope')).toThrow()
})
