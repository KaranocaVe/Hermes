/** 全局 Providers：Theme + ReactQuery + ErrorBoundary + Toaster（可选 Devtools）。 */
import {type ReactNode, useMemo} from 'react'
import {ErrorBoundary} from 'react-error-boundary'
import {Toaster} from 'react-hot-toast'
import {QueryClient, QueryClientProvider} from '@tanstack/react-query'
import {ReactQueryDevtools} from '@tanstack/react-query-devtools'
import {Button, Card} from '@heroui/react'

import {ThemeProvider} from '@/shared/theme/ThemeProvider'

function AppErrorFallback({error, resetErrorBoundary}: { error: Error; resetErrorBoundary: () => void }) {
    return (
        <div style={{padding: 24}}>
            <Card>
                <Card.Header>
                    <Card.Title>Hermes.Web 发生错误</Card.Title>
                    <Card.Description>{error.message}</Card.Description>
                </Card.Header>
                <Card.Content>
                    <pre style={{whiteSpace: 'pre-wrap'}}>{error.stack}</pre>
                </Card.Content>
                <Card.Footer>
                    <Button variant="primary" onPress={resetErrorBoundary}>
                        重新加载
                    </Button>
                </Card.Footer>
            </Card>
        </div>
    )
}

export function AppProviders({children}: { children: ReactNode }) {
    const queryClient = useMemo(
        () =>
            new QueryClient({
                defaultOptions: {
                    queries: {
                        retry: 1,
                        staleTime: 5_000,
                        refetchOnWindowFocus: false,
                    },
                },
            }),
        [],
    )

    const devtoolsFlag = ((import.meta.env as any).VITE_REACT_QUERY_DEVTOOLS as string | undefined) ?? 'on'
    const showDevtools = import.meta.env.DEV && devtoolsFlag !== '0' && devtoolsFlag.toLowerCase() !== 'off'

    return (
        <ErrorBoundary FallbackComponent={AppErrorFallback}>
            <ThemeProvider>
                <QueryClientProvider client={queryClient}>
                    {children}
                    <Toaster position="top-right"/>
                    {showDevtools ? <ReactQueryDevtools initialIsOpen={false}/> : null}
                </QueryClientProvider>
            </ThemeProvider>
        </ErrorBoundary>
    )
}
