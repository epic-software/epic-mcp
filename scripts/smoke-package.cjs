const assert = require('node:assert/strict');
const { execFileSync, spawn } = require('node:child_process');
const { mkdtempSync, readdirSync, rmSync } = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const readline = require('node:readline');

const requiredTools = [
  'findings_register',
  'flags_register',
  'index_catalog',
  'workspace_open',
  'workspace_catalog',
  'domain_driven_design_model_get',
  'workspace_findings_list',
  'settings_pages_list',
  'settings_page_get',
  'settings_page_save',
];

async function verifyHost(executable, env) {
  const child = spawn(executable, [], { env, stdio: ['pipe', 'pipe', 'inherit'], windowsHide: true });
  const closed = new Promise(resolve => child.once('close', resolve));
  let failure;
  child.on('error', error => { failure = error; });
  child.stdin.on('error', error => { failure ??= error; });
  const timeout = setTimeout(() => {
    failure = new Error('MCP smoke test timed out.');
    child.kill();
  }, 30_000);
  const lines = readline.createInterface({ input: child.stdout, crlfDelay: Infinity });
  function send(message) {
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', ...message }) + '\n');
  }

  try {
    send({ id: 1, method: 'initialize', params: {
      protocolVersion: '2025-11-25',
      capabilities: { extensions: { 'io.modelcontextprotocol/ui': { mimeTypes: ['text/html;profile=mcp-app'] } } },
      clientInfo: { name: 'package-smoke-test', version: '1' },
    } });
    for await (const line of lines) {
      const response = JSON.parse(line);
      if (response.error) throw new Error(JSON.stringify(response.error));
      if (response.id === 1) {
        assert(response.result?.protocolVersion, 'Missing initialization result.');
        send({ method: 'notifications/initialized' });
        send({ id: 2, method: 'tools/list', params: {} });
      } else if (response.id === 2) {
        const tools = new Set(response.result?.tools?.map(tool => tool.name));
        for (const name of requiredTools) assert(tools.has(name), 'Missing packaged tool ' + name);
        return;
      }
    }
    throw failure ?? new Error('MCP server exited before smoke test completed.');
  } finally {
    clearTimeout(timeout);
    lines.close();
    child.kill();
    await closed;
  }
}

async function main() {
  const root = path.resolve(process.argv[2]);
  const modulesRoot = path.join(root, 'modules');
  const modules = readdirSync(modulesRoot, { withFileTypes: true }).filter(entry => entry.isDirectory()).map(entry => entry.name);
  const scratch = mkdtempSync(path.join(os.tmpdir(), 'epic-package-'));
  const extension = process.platform === 'win32' ? '.exe' : '';
  try {
    const database = path.join(scratch, 'epic.db');
    const repository = path.resolve(__dirname, '..');
    const options = { cwd: repository, stdio: 'inherit', timeout: 120_000, windowsHide: true };
    execFileSync('dotnet', ['tool', 'restore'], options);
    execFileSync('dotnet', ['ef', 'database', 'update', '--project', 'src/Epic.Database.Migrations', '--', database], options);
    const env = { ...process.env, MCP_MODULES: modules.join(','), MCP_MODULE_ROOT: modulesRoot, EPIC_DATABASE: database };
    delete env.MCP_UI_URL;
    await verifyHost(path.join(root, 'Epic.Mcp.Host' + extension), env);
    console.log('Verified packaged MCP modules ' + modules.join(', '));
  } finally {
    rmSync(scratch, { recursive: true, force: true });
  }
}

main().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
