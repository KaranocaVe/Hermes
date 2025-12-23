/** 基础 HTTP 客户端：统一处理 ProblemDetails、超时与错误消息。 */
import type {ProblemDetails} from '@/shared/api/types'

export class ApiError extends Error {
    readonly status: number
    readonly problem?: ProblemDetails

    constructor(message: string, status: number, problem?: ProblemDetails) {
        super(message)
        this.name = 'ApiError'
        this.status = status
        this.problem = problem
    }
}

function getApiBaseUrl() {
    const base = import.meta.env.VITE_API_BASE_URL
    if (!base) return ''
    return base.endsWith('/') ? base.slice(0, -1) : base
}

export async function apiFetch<T>(path: string, init?: RequestInit): Promise<T> {
    const baseUrl = getApiBaseUrl()
    const url = `${baseUrl}${path}`

    const headers = new Headers(init?.headers)
    if (!headers.has('Content-Type') && init?.body) {
        headers.set('Content-Type', 'application/json')
    }

    let response: Response
    try {
        response = await fetch(url, {...init, headers})
    } catch {
        throw new ApiError('无法连接到后端（网络错误）', 0)
    }
    if (response.status === 204) return undefined as T

    const contentType = response.headers.get('content-type') ?? ''
    const isJson = contentType.includes('application/json')

    if (!response.ok) {
        if (isJson) {
            const problem = (await response.json().catch(() => undefined)) as ProblemDetails | undefined
            const message = problem?.detail ?? problem?.title ?? `请求失败（HTTP ${response.status}）`
            throw new ApiError(message, response.status, problem)
        }

        const text = await response.text().catch(() => '')
        throw new ApiError(text || `请求失败（HTTP ${response.status}）`, response.status)
    }

    if (isJson) return (await response.json()) as T

    const text = await response.text()
    return text as T
}
