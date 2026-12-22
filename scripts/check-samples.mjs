// Builds the samples, and runs those that bring their own broker to their end.
//
//   node scripts/check-samples.mjs
//
// Left out are the samples of Surgewave.AI.*: its packages are on no public feed yet, so nothing outside a machine with
// the Surgewave.Ai repository next to this one can restore them. A sample is recognized by what its project references,
// so a new one is checked without being listed anywhere.
import { spawn } from 'node:child_process';
import { globSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { basename, dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const atOnce = 3;
const longestRun = 120_000;

const projects = globSync('src/**/*.csproj', { cwd: root })
  .map(path => path.replaceAll('\\', '/'))
  .filter(path => !/\/(bin|obj)\//.test(path))
  .sort()
  .map(path => ({ path, name: basename(path, '.csproj'), text: readFileSync(resolve(root, path), 'utf8') }));
const unpublished = projects.filter(p => /Include="Kuestenlogik\.Surgewave\.(AI\.|ML")/.test(p.text));
const checked = projects.filter(p => !unpublished.includes(p));
const withBroker = checked.filter(p => p.text.includes('Include="Kuestenlogik.Surgewave.Runtime"'));

if (withBroker.length === 0) throw new Error('No sample with a broker of its own was found: the search is wrong');
console.log(`${checked.length} projects; not checked, their packages are unpublished: ${unpublished.map(p => p.name).join(', ')}`);

const filter = resolve(root, 'artifacts/checked-samples.slnf');
mkdirSync(dirname(filter), { recursive: true });
writeFileSync(filter, JSON.stringify({
  solution: { path: '../Kuestenlogik.Surgewave.Samples.slnx', projects: checked.map(p => p.path) },
}));

const build = await run(['build', filter, '-c', 'Release', '-nologo', '-v', 'q']);
if (build.code !== 0) {
  console.error(build.output);
  process.exit(1);
}
console.log('built');

const failed = [];
const queue = [...withBroker];
await Promise.all(Array.from({ length: atOnce }, async () => {
  for (let sample = queue.shift(); sample; sample = queue.shift()) {
    const result = await run([resolve(root, `artifacts/bin/${sample.name}/Release/${sample.name}.dll`)], longestRun);
    console.log(`${result.code === 0 ? 'ok    ' : 'FAILED'} ${sample.name} (${Math.round(result.took / 1000)} s)`);
    if (result.code !== 0) {
      failed.push(sample.name);
      console.error(result.output.split('\n').slice(-40).join('\n'));
    }
  }
}));
process.exit(failed.length === 0 ? 0 : 1);

function run(args, timeout) {
  return new Promise((done, broken) => {
    const started = Date.now();
    const child = spawn('dotnet', args, { cwd: root, stdio: ['ignore', 'pipe', 'pipe'], timeout, killSignal: 'SIGKILL' });
    let output = '';
    child.stdout.on('data', data => { output += data; });
    child.stderr.on('data', data => { output += data; });
    child.on('error', broken);
    child.on('close', (code, signal) => done({ code: code ?? signal, output, took: Date.now() - started }));
  });
}
