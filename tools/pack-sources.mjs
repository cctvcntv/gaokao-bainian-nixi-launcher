// 打包 7 门学科的离线安装包（zip）并生成 源/manifest.json
// 用法: node --no-warnings tools/pack-sources.mjs
// 载荷结构: package.json / LICENSE / server/** / dist/** / data/**（内容种子）/ node_modules/**（express+multer 精简依赖）
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import crypto from 'node:crypto';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..');
const WORKSPACE = path.resolve(ROOT, '..');
const OUT_DIR = path.join(ROOT, '源');
const DEPS_DIR = path.join(ROOT, 'build', 'deps', 'node_modules');

const SUBJECTS = [
  { key: 'chinese', cn: '语文', dir: '百日逆袭（语文）' },
  { key: 'math', cn: '数学', dir: '百日逆袭（数学）' },
  { key: 'english', cn: '英语', dir: '百日逆袭（英语）' },
  { key: 'physics', cn: '物理', dir: '百日逆袭（物理）' },
  { key: 'chemistry', cn: '化学', dir: '百日逆袭（化学）' },
  { key: 'biology', cn: '生物', dir: '百日逆袭（生物）' },
  { key: 'geography', cn: '地理', dir: '百日逆袭（地理）', optional: true },
  { key: 'history', cn: '历史', dir: '百日逆袭（历史）' },
];

const DATA_EXCLUDE_FILES = new Set([
  'app.db', 'app.db-wal', 'app.db-shm', 'app.db.seed',
  'server.err.log', 'server.out.log', 'server-err.log', 'server-out.log',
]);
const DATA_EXCLUDE_DIRS = new Set(['backups', 'updates']);

function sha256File(file) {
  return crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
}

function copyFile(src, dst) {
  fs.mkdirSync(path.dirname(dst), { recursive: true });
  fs.copyFileSync(src, dst);
}

/** 递归复制目录（不使用 fs.cpSync：本机 Node 22.23.1 的 cpSync 存在崩溃问题） */
function copyDir(srcDir, dstDir) {
  fs.mkdirSync(dstDir, { recursive: true });
  for (const ent of fs.readdirSync(srcDir, { withFileTypes: true })) {
    const src = path.join(srcDir, ent.name);
    const dst = path.join(dstDir, ent.name);
    if (ent.isDirectory()) copyDir(src, dst);
    else if (ent.isFile()) copyFile(src, dst);
  }
}

/** 复制 data：仅内容种子，排除运行期数据库/日志/备份/上传内容；保留空 uploads 目录 */
function copyData(srcDir, dstDir) {
  fs.mkdirSync(dstDir, { recursive: true });
  fs.mkdirSync(path.join(dstDir, 'uploads'), { recursive: true });
  for (const ent of fs.readdirSync(srcDir, { withFileTypes: true })) {
    const name = ent.name;
    const src = path.join(srcDir, name);
    const dst = path.join(dstDir, name);
    if (ent.isDirectory()) {
      if (DATA_EXCLUDE_DIRS.has(name) || name === 'uploads') continue;
      copyDir(src, dst);
    } else {
      if (DATA_EXCLUDE_FILES.has(name) || /\.log$/i.test(name) || /^app\.db/i.test(name)) continue;
      copyFile(src, dst);
    }
  }
}

function log(s) { console.log('[pack] ' + s); }

fs.mkdirSync(OUT_DIR, { recursive: true });

// 读取旧清单：当某学科源码目录不存在（例如在仅含本仓库的机器上构建）时沿用已有离线包
let oldManifest = null;
try { oldManifest = JSON.parse(fs.readFileSync(path.join(OUT_DIR, 'manifest.json'), 'utf8')); } catch { /* ignore */ }
const usedFiles = new Set();

const tmpBase = fs.mkdtempSync(path.join(os.tmpdir(), 'bn-launcher-pack-'));
const manifest = {
  schema: 1,
  generatedAt: new Date().toISOString(),
  note: '高考百日逆袭 · 学科离线安装包清单（启动器读取）',
  subjects: {},
};

try {
  for (const s of SUBJECTS) {
    const srcRoot = path.join(WORKSPACE, s.dir);
    const pkgFile = path.join(srcRoot, 'package.json');
    const distIndex = path.join(srcRoot, 'dist', 'index.html');
    const serverIndex = path.join(srcRoot, 'server', 'index.js');
    if (!fs.existsSync(pkgFile) || !fs.existsSync(distIndex) || !fs.existsSync(serverIndex)) {
      const prev = oldManifest && oldManifest.subjects ? oldManifest.subjects[s.key] : null;
      if (prev && prev.file && fs.existsSync(path.join(OUT_DIR, prev.file))) {
        manifest.subjects[s.key] = prev;
        usedFiles.add(prev.file);
        log(`${s.cn}：未找到学科源码目录，沿用已有离线包 ${prev.file}`);
      } else {
        log(`${s.cn}：缺少可部署的完整系统（package.json / dist / server），跳过${s.optional ? '（该学科暂未上线）' : ''}`);
      }
      continue;
    }
    if (!fs.existsSync(DEPS_DIR)) {
      console.error('缺少运行时依赖：' + DEPS_DIR + '，请先在 build/deps 执行 npm install');
      process.exit(1);
    }
    const pkg = JSON.parse(fs.readFileSync(pkgFile, 'utf8'));
    const version = String(pkg.version || '0.0.0');
    const stage = path.join(tmpBase, s.key);
    fs.mkdirSync(stage, { recursive: true });

    copyFile(pkgFile, path.join(stage, 'package.json'));
    if (fs.existsSync(path.join(srcRoot, 'LICENSE'))) copyFile(path.join(srcRoot, 'LICENSE'), path.join(stage, 'LICENSE'));
    copyDir(path.join(srcRoot, 'server'), path.join(stage, 'server'));
    copyDir(path.join(srcRoot, 'dist'), path.join(stage, 'dist'));
    copyData(path.join(srcRoot, 'data'), path.join(stage, 'data'));
    copyDir(DEPS_DIR, path.join(stage, 'node_modules'));

    // 记录学科标识，供部署后校验
    const entries = ['package.json', 'server', 'dist', 'data', 'node_modules'];
    if (fs.existsSync(path.join(stage, 'LICENSE'))) entries.push('LICENSE');

    const file = `${s.key}-${version}.zip`;
    const outFile = path.join(OUT_DIR, file);
    const r = spawnSync('tar', ['-a', '-cf', outFile, '-C', stage, ...entries], { encoding: 'utf8' });
    if (r.status !== 0 || !fs.existsSync(outFile)) {
      console.error(`[pack] ${s.cn} 打包失败：` + (r.stderr || r.stdout));
      process.exit(1);
    }
    const size = fs.statSync(outFile).size;
    const sha256 = sha256File(outFile);
    manifest.subjects[s.key] = {
      name: s.cn,
      packageName: pkg.name || '',
      version,
      file,
      size,
      sha256,
      packedAt: new Date().toISOString(),
    };
    usedFiles.add(file);
    log(`${s.cn} v${version} → ${file}  ${(size / 1024 / 1024).toFixed(2)} MB  sha256=${sha256.slice(0, 16)}…`);
  }
  // 清理不再被清单引用的旧 zip
  for (const f of fs.readdirSync(OUT_DIR)) {
    if (f.endsWith('.zip') && !usedFiles.has(f)) {
      try { fs.unlinkSync(path.join(OUT_DIR, f)); } catch { /* ignore */ }
    }
  }
  fs.writeFileSync(path.join(OUT_DIR, 'manifest.json'), JSON.stringify(manifest, null, 2) + '\n', 'utf8');
  log('manifest.json 已生成，包含学科：' + Object.keys(manifest.subjects).join(', '));
} finally {
  try { fs.rmSync(tmpBase, { recursive: true, force: true }); } catch { /* ignore */ }
}
