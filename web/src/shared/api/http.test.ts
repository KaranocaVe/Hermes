import {afterEach, expect, test, vi} from 'vitest'

import {ApiError, apiFetch} from '@/shared/api/http'

afterEach(() => {
    vi.unstubAllGlobals()
})

test('apiFetch throws ApiError for ProblemDetails json', async () => {
    vi.stubGlobal(
        'fetch',
        vi.fn(async () => {
            return new Response(JSON.stringify({title: 'Bad Request', status: 400}), {
                status: 400,
                headers: {'content-type': 'application/json; charset=utf-8'},
            })
        }),
    )

    await expect(apiFetch('/api/test')).rejects.toBeInstanceOf(ApiError)
})

