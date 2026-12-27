// What a first visit downloads, by kind, plain and with Brotli 11 (what a web server would send).
//
//     node scripts/sizes.mjs <publish>/wwwroot [<another>/wwwroot]
import { readFile, readdir } from 'node:fs/promises';
import { join } from 'node:path';
import { promisify } from 'node:util';
import { brotliCompress, constants } from 'node:zlib';

const compress = promisify(brotliCompress);

const kinds = [
    ['native code (runtime, Skia, HarfBuzz)', name => name === 'dotnet.native.wasm'],
    ['HultUI', name => /^HultUI.*\.wasm$/.test(name)],
    ['the page and its sample', name => /^WasmHello\.wasm$|^main\.js$|\.html$/.test(name)],
    ['SkiaSharp, HarfBuzzSharp, Markdig', name => /^(SkiaSharp|HarfBuzzSharp|Markdig).*\.wasm$/.test(name)],
    ['.NET libraries', name => /\.wasm$/.test(name)],
    ['.NET scripts', name => /\.js$/.test(name)],
    ['fonts', name => /\.ttf$/.test(name)],
];

async function files(folder) {
    const found = [];
    for (const entry of await readdir(folder, { withFileTypes: true })) {
        const path = join(folder, entry.name);
        if (entry.isDirectory()) found.push(...await files(path));
        // Not downloaded by the page: symbols, maps, the settings of a server, files already compressed.
        else if (/\.(wasm|js|html|ttf)$/.test(entry.name)) found.push([entry.name, path]);
    }
    return found;
}

for (const site of process.argv.slice(2)) {
    const sums = new Map(kinds.map(([name]) => [name, [0, 0]]));
    await Promise.all((await files(site)).map(async ([name, path]) => {
        const bytes = await readFile(path);
        const small = await compress(bytes, {
            params: { [constants.BROTLI_PARAM_QUALITY]: 11, [constants.BROTLI_PARAM_SIZE_HINT]: bytes.length },
        });
        const sum = sums.get(kinds.find(([, is]) => is(name))[0]);
        sum[0] += bytes.length;
        sum[1] += small.length;
    }));
    const mb = bytes => (bytes / 1e6).toFixed(2).padStart(7);
    console.log(site);
    for (const [name, [plain, small]] of sums) console.log(`${mb(plain)} MB ${mb(small)} MB  ${name}`);
    const total = i => [...sums.values()].reduce((sum, value) => sum + value[i], 0);
    console.log(`${mb(total(0))} MB ${mb(total(1))} MB  total\n`);
}
