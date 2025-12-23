// Orchestrates screenshot runs: starts dbworker+server, then runs Playwright screenshot specs.
import {spawn} from 'node:child_process'
import fs from 'node:fs'
import path from 'node:path'
import process from 'node:process'
import {fileURLToPath} from 'node:url'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
const webDir = path.resolve(__dirname, '..')
const repoRoot = path.resolve(webDir, '..')

const runId = process.env.HERMES_SCREENSHOT_RUN_ID ?? new Date().toISOString().replace(/[:.]/g, '-')
const runDir = (() => {
    const env = process.env.HERMES_SCREENSHOT_DIR
    if (env) return path.isAbsolute(env) ? env : path.resolve(repoRoot, env)
    return path.join(repoRoot, 'artifacts', 'report-screenshots', runId)
})()

const backendPort = process.env.HERMES_SCREENSHOT_BACKEND_PORT ?? '5291'
const backendUrl = process.env.HERMES_BACKEND_URL ?? `http://localhost:${backendPort}`
const pipeName = process.env.HERMES_SCREENSHOT_PIPE_NAME ?? `hermesdb-shots-${backendPort}`
const dbPath = process.env.HERMES_SCREENSHOT_DB_PATH ?? path.join(runDir, 'hermes-screenshots.db')
const dotnetConfig = process.env.HERMES_SCREENSHOT_DOTNET_CONFIG ?? (process.env.CI ? 'Release' : 'Debug')

const children = []
let shuttingDown = false

function spawnProc(command, args, {cwd, env} = {}) {
    const child = spawn(command, args, {
        cwd,
        env: {...process.env, ...env},
        detached: process.platform !== 'win32',
        stdio: 'inherit',
    })
    children.push(child)
    return child
}

function runOnce(command, args, {cwd, env} = {}) {
    return new Promise((resolve, reject) => {
        const child = spawn(command, args, {
            cwd,
            env: {...process.env, ...env},
            stdio: 'inherit',
        })
        child.on('error', reject)
        child.on('exit', (code) => {
            if (code === 0) resolve()
            else reject(new Error(`${command} ${args.join(' ')} exited with code ${code ?? 'null'}`))
        })
    })
}

async function waitForHttpOk(url, timeoutMs) {
    const deadline = Date.now() + timeoutMs
    while (Date.now() < deadline) {
        try {
            const res = await fetch(url, {method: 'GET'})
            if (res.ok) return
        } catch {
            // ignore
        }
        await new Promise((r) => setTimeout(r, 250))
    }
    throw new Error(`Timeout waiting for ${url}`)
}

async function shutdown(exitCode) {
    if (shuttingDown) return
    shuttingDown = true

    for (const child of children.reverse()) {
        if (!child.pid) continue
        try {
            if (process.platform === 'win32') child.kill('SIGINT')
            else process.kill(-child.pid, 'SIGINT')
        } catch {
            // ignore
        }
    }

    await new Promise((r) => setTimeout(r, 600))

    for (const child of children.reverse()) {
        if (!child.pid) continue
        if (child.killed) continue
        try {
            if (process.platform === 'win32') child.kill('SIGKILL')
            else process.kill(-child.pid, 'SIGKILL')
        } catch {
            // ignore
        }
    }

    process.exit(exitCode)
}

process.on('SIGINT', () => void shutdown(130))
process.on('SIGTERM', () => void shutdown(143))

fs.mkdirSync(runDir, {recursive: true})
for (const file of [dbPath, `${dbPath}.lock`, `${dbPath}.bak`]) {
    try {
        if (fs.existsSync(file)) fs.rmSync(file, {force: true})
    } catch {
        // ignore
    }
}

console.log(`[screenshots:full] runDir=${runDir}`)
console.log(`[screenshots:full] backendUrl=${backendUrl} pipe=${pipeName} db=${dbPath}`)
console.log(`[screenshots:full] dotnetConfig=${dotnetConfig}`)

await runOnce('dotnet', ['build', path.join(repoRoot, 'src/Hermes.DbWorker/Hermes.DbWorker.csproj'), '--configuration', dotnetConfig], {
    cwd: repoRoot,
})
await runOnce('dotnet', ['build', path.join(repoRoot, 'src/Hermes.Server/Hermes.Server.csproj'), '--configuration', dotnetConfig], {
    cwd: repoRoot,
})

spawnProc(
    'dotnet',
    [
        'run',
        '--project',
        path.join(repoRoot, 'src/Hermes.DbWorker'),
        '--configuration',
        dotnetConfig,
        '--no-build',
        '--no-launch-profile',
        '--',
        '--db',
        dbPath,
        '--pipe',
        pipeName,
    ],
    {cwd: repoRoot},
)

spawnProc(
    'dotnet',
    ['run', '--project', path.join(repoRoot, 'src/Hermes.Server'), '--configuration', dotnetConfig, '--no-build', '--no-launch-profile'],
    {
        cwd: repoRoot,
        env: {
            ASPNETCORE_ENVIRONMENT: 'Development',
            ASPNETCORE_URLS: backendUrl,
            HermesDb__PipeName: pipeName,
        },
    },
)

await waitForHttpOk(`${backendUrl}/health`, 120_000)

const npmCmd = process.platform === 'win32' ? 'npm.cmd' : 'npm'
const shots = spawnProc(npmCmd, ['run', 'screenshots'], {
    cwd: webDir,
    env: {
        HERMES_BACKEND_URL: backendUrl,
        HERMES_SCREENSHOT_DIR: runDir,
    },
})

shots.on('exit', (code) => void shutdown(code ?? 1))
