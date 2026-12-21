// Regenerates the API contract files, or checks that they are current.
//
//   node src/Credere.Api/OpenApi/generate-api-contract.mjs            writes both files
//   node src/Credere.Api/OpenApi/generate-api-contract.mjs --check    fails when either file differs
//
// Run it as `pnpm --dir web api:generate` and `pnpm --dir web api:check` (ADR-0014, D3).
// The OpenAPI description comes from the API's own code (ASP.NET Core build-time generation) and
// the TypeScript types come from that description. Neither file is edited by hand.

import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const apiProject = join(repoRoot, 'src', 'Credere.Api', 'Credere.Api.csproj');
const specPath = join(repoRoot, 'docs', 'openapi', 'credere-api.json');
const typesPath = join(repoRoot, 'web', 'lib', 'generated', 'api.d.ts');
const openapiTypescript = join(
  repoRoot,
  'web',
  'node_modules',
  '.bin',
  process.platform === 'win32' ? 'openapi-typescript.cmd' : 'openapi-typescript',
);

const check = process.argv.includes('--check');
const unknown = process.argv.slice(2).filter((argument) => argument !== '--check');
if (unknown.length > 0) {
  console.error(`Unknown argument: ${unknown.join(' ')}. The only option is --check.`);
  process.exit(2);
}

// A failure the script reports itself. Throwing, rather than calling process.exit, lets the
// finally block at the end remove the scratch directory before the process ends.
class ContractError extends Error {}

function run(command, args) {
  const result = spawnSync(command, args, {
    cwd: repoRoot,
    stdio: 'inherit',
    shell: process.platform === 'win32' && command.endsWith('.cmd'),
  });
  if (result.error || result.status !== 0) {
    throw new ContractError(`Command failed: ${command} ${args.join(' ')}`);
  }
}

// Line endings and the final newline never count as drift.
function normalize(text) {
  return text.replace(/\r\n/g, '\n').replace(/\n*$/, '\n');
}

function read(path) {
  return existsSync(path) ? normalize(readFileSync(path, 'utf8')) : null;
}

if (!existsSync(openapiTypescript)) {
  console.error('openapi-typescript is not installed. Run `pnpm --dir web install` first.');
  process.exit(1);
}

const workDirectory = mkdtempSync(join(tmpdir(), 'credere-api-contract-'));
try {
  // 1. Build the API with document generation switched on, into a scratch directory.
  run('dotnet', [
    'build',
    apiProject,
    '--nologo',
    '--no-incremental',
    '-p:OpenApiGenerateDocuments=true',
    `-p:OpenApiDocumentsDirectory=${workDirectory}`,
  ]);
  const generatedSpec = join(workDirectory, 'credere-api.json');
  if (!existsSync(generatedSpec)) {
    throw new ContractError(`The build did not write ${generatedSpec}.`);
  }
  const spec = normalize(readFileSync(generatedSpec, 'utf8'));
  const normalizedSpec = join(workDirectory, 'normalized.json');
  writeFileSync(normalizedSpec, spec);

  // 2. Generate the TypeScript types from that description.
  const generatedTypes = join(workDirectory, 'api.d.ts');
  run(openapiTypescript, [normalizedSpec, '--output', generatedTypes]);
  const types = normalize(readFileSync(generatedTypes, 'utf8'));

  // 3. Write both files, or compare them.
  if (check) {
    const stale = [];
    if (read(specPath) !== spec) stale.push('docs/openapi/credere-api.json');
    if (read(typesPath) !== types) stale.push('web/lib/generated/api.d.ts');
    if (stale.length > 0) {
      throw new ContractError(
        `Out of date: ${stale.join(', ')}. Run \`pnpm --dir web api:generate\` and commit the result.`,
      );
    }
    console.log('The OpenAPI description and the generated types are current.');
  } else {
    mkdirSync(dirname(specPath), { recursive: true });
    mkdirSync(dirname(typesPath), { recursive: true });
    writeFileSync(specPath, spec);
    writeFileSync(typesPath, types);
    console.log('Wrote docs/openapi/credere-api.json and web/lib/generated/api.d.ts.');
  }
} catch (error) {
  if (!(error instanceof ContractError)) throw error;
  console.error(error.message);
  process.exitCode = 1;
} finally {
  rmSync(workDirectory, { recursive: true, force: true });
}
