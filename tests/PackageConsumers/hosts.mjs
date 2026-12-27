import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { readFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { extname, join } from 'node:path';
import { createInterface } from 'node:readline';

export async function startHost(run, target, variant) {
    const cwd = join(run, 'published', target + '-' + variant);
    if (target === 'Wasm') return serveWasm(join(cwd, 'wwwroot'));
    const child = spawn('dotnet', ['Server.dll', '--urls', 'http://127.0.0.1:0'], {
        cwd, windowsHide: true, env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Production' }
    });
    const errors = [];
    child.stderr.on('data', data => errors.push(data.toString()));
    const host = { errors, calls: 0, close: () => child.kill() };
    try {
        await new Promise((resolve, reject) => {
            const timer = setTimeout(() => reject(Error('Server startup timed out')), 30000);
            child.on('error', reject);
            child.on('exit', code => {
                clearTimeout(timer);
                reject(Error('Server exited ' + code + ' ' + errors.join('\n')));
            });
            createInterface({ input: child.stdout }).on('line', line => {
                if (/fail:|crit:/.test(line)) errors.push(line);
                if (line.includes('Request starting') && line.includes('/api/profile/42')) host.calls++;
                const match = line.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/);
                if (!match) return;
                clearTimeout(timer);
                host.url = match[1];
                resolve();
            });
        });
        return host;
    } catch (error) {
        host.close();
        throw error;
    }
}

async function serveWasm(root) {
    const host = { errors: [], calls: 0 };
    const types = { '.js': 'text/javascript', '.wasm': 'application/wasm', '.json': 'application/json' };
    const server = createServer(async (request, response) => {
        const path = new URL(request.url, 'http://127.0.0.1').pathname;
        if (path === '/api/profile/42') {
            host.calls++;
            response.end('Ada');
            return;
        }
        try {
            if (path.startsWith('/_framework/')) {
                const bytes = await readFile(join(root, path + '.br'));
                response.writeHead(200, { 'Content-Type': types[extname(path)] ?? 'application/octet-stream',
                    'Content-Encoding': 'br', 'Content-Length': bytes.length });
                response.end(bytes);
            } else {
                const bytes = await readFile(join(root, 'index.html'));
                response.writeHead(200, { 'Content-Type': 'text/html' });
                response.end(bytes);
            }
        } catch (error) {
            host.errors.push(error.message);
            response.writeHead(404).end();
        }
    });
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    host.url = 'http://127.0.0.1:' + server.address().port;
    host.close = () => server.close();
    return host;
}
