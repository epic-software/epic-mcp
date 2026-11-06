const { spawn } = require('node:child_process');
const path = require('node:path');
const readline = require('node:readline');

const root = process.argv[2];
const executable = path.join(root, process.platform === 'win32' ? 'Epic.Mcp.Host.exe' : 'Epic.Mcp.Host');
const child = spawn(executable, [], { env: { ...process.env, MCP_MODULES: 'prompt-assistance' }, stdio: ['pipe', 'pipe', 'inherit'] });
const timeout = setTimeout(() => { console.error('MCP smoke test timed out'); child.kill(); process.exitCode = 1; }, 30000);
child.on('error', error => { console.error(error); clearTimeout(timeout); process.exitCode = 1; });
child.on('exit', code => { clearTimeout(timeout); if (!passed) { console.error(`MCP server exited before smoke test completed: ${code}`); process.exitCode = 1; } });
let passed = false;
function send(message) { child.stdin.write(JSON.stringify(message) + '\n'); }
readline.createInterface({ input: child.stdout }).on('line', line => {
  try {
    const response = JSON.parse(line);
    if (response.error) throw new Error(JSON.stringify(response.error));
    if (response.id === 1) {
      if (!response.result?.protocolVersion) throw new Error('Missing initialization result');
      send({ jsonrpc: '2.0', method: 'notifications/initialized' });
      send({ jsonrpc: '2.0', id: 2, method: 'tools/list', params: {} });
    } else if (response.id === 2) {
      if (!response.result?.tools?.some(tool => tool.name === 'prompt_evaluate')) throw new Error('Prompt module tool missing');
      passed = true;
      clearTimeout(timeout);
      child.kill();
    }
  } catch (error) { console.error(error); child.kill(); process.exitCode = 1; }
});
send({ jsonrpc: '2.0', id: 1, method: 'initialize', params: { protocolVersion: '2025-03-26', capabilities: {}, clientInfo: { name: 'package-smoke-test', version: '1' } } });
