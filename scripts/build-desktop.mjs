import { execFileSync } from 'node:child_process';
import { chmodSync, copyFileSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const platforms = {
  'win32-x64': ['x86_64-pc-windows-msvc', 'win-x64', 'nsis'],
  'darwin-arm64': ['aarch64-apple-darwin', 'osx-arm64', 'app,dmg'],
  'darwin-x64': ['x86_64-apple-darwin', 'osx-x64', 'app,dmg'],
  'linux-x64': ['x86_64-unknown-linux-gnu', 'linux-x64', 'deb,appimage'],
};
const platform = platforms[`${process.platform}-${process.arch}`];
if (!platform) throw new Error('Unsupported desktop build host. Use a native Windows x64, macOS, or Linux x64 build host.');
const [target, rid, bundles] = platform;
const args = process.argv.slice(2);
if (args.length && !(args.length === 2 && args[0] === '--bundles')) {
  throw new Error('Usage: npm run desktop:build -- [--bundles app]');
}

const cwd = fileURLToPath(new URL('..', import.meta.url));
const run = (file, args) => execFileSync(file, args, { cwd, stdio: 'inherit' });
const output = `src-tauri/target/sidecar/${target}`;
const binaries = join(cwd, 'src-tauri/binaries');
const suffix = process.platform === 'win32' ? '.exe' : '';
const sidecar = join(binaries, `wechat-viewer-server-${target}${suffix}`);

run('dotnet', ['publish', 'server/WechatViewer.csproj', '-c', 'Release', '-r', rid,
  '--self-contained', 'true', '-p:DesktopBundle=true', '-p:PublishSingleFile=true',
  '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=None',
  '--artifacts-path', 'src-tauri/target/dotnet', '-o', output]);
mkdirSync(binaries, { recursive: true });
copyFileSync(join(cwd, output, `WechatViewer${suffix}`), sidecar);
if (!suffix) chmodSync(sidecar, 0o755);
run(process.execPath, ['scripts/smoke-desktop.mjs', sidecar]);
run(process.execPath, ['node_modules/@tauri-apps/cli/tauri.js', 'build', '--ci', '--target', target,
  ...(args.length ? args : ['--bundles', bundles]), '--', '--locked']);
