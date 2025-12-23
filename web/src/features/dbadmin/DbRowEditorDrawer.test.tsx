/** 行编辑 Drawer 的交互测试（输入校验与 SQL 生成）。 */
import {render, screen} from '@testing-library/react'
import {expect, test} from 'vitest'

import {DbRowEditorDrawer} from '@/features/dbadmin/DbRowEditorDrawer'
import type {DbTableSchemaDto} from '@/shared/api/types'

test('DbRowEditorDrawer does not crash if schema changes before opening', () => {
    const schemaA: DbTableSchemaDto = {
        name: 't1',
        primaryKey: 'id',
        primaryKeyIndex: 0,
        columns: [
            {name: 'id', type: 'INT', nullable: false},
            {name: 'name', type: 'STRING', nullable: true},
        ],
        indexes: [],
    }

    const schemaB: DbTableSchemaDto = {
        name: 't2',
        primaryKey: 'id',
        primaryKeyIndex: 0,
        columns: [
            {name: 'id', type: 'INT', nullable: false},
            {name: 'title', type: 'STRING', nullable: true},
        ],
        indexes: [],
    }

    const {rerender} = render(
        <DbRowEditorDrawer
            open={false}
            mode="insert"
            tableName="t1"
            schema={schemaA}
            initialRow={null}
            onOpenChange={() => void 0}
            onSubmit={() => void 0}
        />,
    )

    rerender(
        <DbRowEditorDrawer
            open
            mode="update"
            tableName="t2"
            schema={schemaB}
            initialRow={{id: 1, title: 'x'}}
            onOpenChange={() => void 0}
            onSubmit={() => void 0}
        />,
    )

    expect(screen.getByTestId('db-row-editor-backdrop')).toBeInTheDocument()
    expect(screen.getByRole('textbox', {name: 'title'})).toBeInTheDocument()
})
