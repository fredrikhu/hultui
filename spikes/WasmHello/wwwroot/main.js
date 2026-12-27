// The page's half of the spike: the WebGL context, the loop and the input. Program.cs is the other half.
//
//   ?show=list    the long list instead of the Fluent sample
//   ?measure=1    run the measurements by itself and post them to /result (serve.py)
import { dotnet } from './_framework/dotnet.js';

const query = new URLSearchParams(location.search);
const canvas = document.getElementById('canvas');
const typing = document.getElementById('typing');
const times = {};
const mark = name => { times[name] = +performance.now().toFixed(1); };

// Beside the runtime, not after it.
const fonts = ['DejaVuSans.ttf', 'DejaVuSans-Bold.ttf', 'DejaVuSansMono.ttf']
    .map(name => fetch(`fonts/${name}`).then(r => r.arrayBuffer()));

const runtime = await dotnet.create();
mark('runtimeReady');

let typingHere = false;
runtime.setModuleImports('main.js', {
    setCursor: css => { canvas.style.cursor = css; },
    setTitle: title => { document.title = title; },
    startText: kind => {
        typingHere = true;
        typing.inputMode = kind === 'Number' ? 'decimal' : 'text';
        typing.value = '';
        typing.focus({ preventScroll: true });
    },
    stopText: () => { typingHere = false; canvas.focus({ preventScroll: true }); },
    placeText: (x, y, height) => {
        typing.style.left = `${x}px`;
        typing.style.top = `${y}px`;
        typing.style.height = `${height}px`;
    },
    // Allowed without asking, as it happens in answer to a key or a click.
    writeClipboard: text => { navigator.clipboard?.writeText(text).catch(e => console.warn('clipboard', e)); },
});

const { WasmHello: { Host: host } } = await runtime.getAssemblyExports('WasmHello.dll');
await runtime.runMain('WasmHello.dll', []);
for (const font of fonts) host.AddFont(new Uint8Array(await font));
mark('fontsReady');

const size = () => {
    const scale = window.devicePixelRatio;
    return [Math.max(1, Math.round(innerWidth * scale)), Math.max(1, Math.round(innerHeight * scale)), scale];
};

function openCanvas() {
    const GL = runtime.Module.GL;
    const context = GL.createContext(canvas, {
        majorVersion: 2, minorVersion: 0, alpha: 0, depth: 0, stencil: 8, antialias: 0,
        premultipliedAlpha: 1, preserveDrawingBuffer: 0, powerPreference: 'default', failIfMajorPerformanceCaveat: 0,
        enableExtensionsByDefault: 1, explicitSwapControl: 0, renderViaOffscreenBackBuffer: 0,
    });
    if (!context) throw new Error('no WebGL 2');
    GL.makeContextCurrent(context);
    return GL.currentContext.GLctx;
}

if (query.get('measure') === 'bench') {
    // Drawn in memory: the same work as spikes/WasmHello.Desktop does.
    await new Promise(resolve => setTimeout(resolve, 200));
    await post({ kind: 'bench', ...JSON.parse(host.Measure()) });
} else {
    const [width, height, scale] = size();
    canvas.width = width;
    canvas.height = height;
    const gl = openCanvas();
    mark('canvasReady');
    host.Start(width, height, scale, query.get('show') ?? '');
    mark('started');
    host.Frame(0, false);
    mark('firstFrameDrawn');
    requestAnimationFrame(() => setTimeout(() => mark('firstFrameShown')));
    listen();
    if (query.has('measure')) measure(gl);
    else loop();
}

function resizeIfNeeded() {
    const [width, height, scale] = size();
    if (width === canvas.width && height === canvas.height && scale === resizeIfNeeded.scale) return false;
    resizeIfNeeded.scale = scale;
    canvas.width = width;
    canvas.height = height;
    host.Resize(width, height, scale);
    return true;
}

function loop() {
    let last = performance.now();
    resizeIfNeeded.scale = window.devicePixelRatio;
    const step = now => {
        const resized = resizeIfNeeded();
        host.Frame(Math.max(0, now - last), resized);
        last = now;
        requestAnimationFrame(step);
    };
    requestAnimationFrame(step);
}

function listen() {
    const modifiers = e => (e.shiftKey ? 1 : 0) | (e.ctrlKey ? 2 : 0) | (e.altKey ? 4 : 0) | (e.metaKey ? 8 : 0);
    let lastX = 0, lastY = 0;

    canvas.addEventListener('pointermove', e => {
        if (e.pointerType === 'touch') { host.Touch(e.pointerId, 1, e.offsetX, e.offsetY, modifiers(e)); return; }
        host.PointerMove(e.offsetX, e.offsetY, e.offsetX - lastX, e.offsetY - lastY, modifiers(e));
        lastX = e.offsetX;
        lastY = e.offsetY;
    });
    const button = down => e => {
        // The canvas would take the keyboard from the hidden field; HultUI says who has it.
        e.preventDefault();
        if (down) {
            canvas.setPointerCapture(e.pointerId);
            if (!typingHere) canvas.focus({ preventScroll: true });
        }
        if (e.pointerType === 'touch') host.Touch(e.pointerId, down ? 0 : 2, e.offsetX, e.offsetY, modifiers(e));
        else host.PointerButton(e.offsetX, e.offsetY, e.button, down, modifiers(e));
    };
    canvas.addEventListener('pointerdown', button(true));
    canvas.addEventListener('pointerup', button(false));
    canvas.addEventListener('pointercancel', e => {
        if (e.pointerType === 'touch') host.Touch(e.pointerId, 3, e.offsetX, e.offsetY, 0);
    });
    canvas.addEventListener('mousedown', e => e.preventDefault());
    canvas.addEventListener('pointerleave', () => host.PointerLeft());
    canvas.addEventListener('contextmenu', e => e.preventDefault());
    canvas.addEventListener('wheel', e => {
        e.preventDefault();
        // A notch is 100 pixels in Chromium and 3 lines in Firefox.
        const notch = e.deltaMode === 1 ? 3 : e.deltaMode === 2 ? 1 : 100;
        host.Wheel(e.offsetX, e.offsetY, e.deltaX / notch, -e.deltaY / notch, modifiers(e));
    }, { passive: false });

    let pasting = null;
    window.addEventListener('keydown', e => {
        if (e.isComposing || e.keyCode === 229) return;
        const command = e.ctrlKey || e.metaKey;
        if (command && e.code === 'KeyV') { pasting = e; return; }   // The paste event has the text, and comes next.
        host.Key(e.code, e.key, true, e.repeat, modifiers(e));
        // The browser keeps its own keys; a key that types goes on to the hidden field.
        const types = e.key.length === 1 && !command;
        const browsers = e.code === 'F5' || e.code === 'F11' || e.code === 'F12' || (command && 'RTWNL'.includes(e.key.toUpperCase()));
        if (!browsers && !(types && typingHere) && e.key !== 'Process' && e.key !== 'Dead') e.preventDefault();
    });
    window.addEventListener('keyup', e => host.Key(e.code, e.key, false, false, modifiers(e)));
    window.addEventListener('paste', e => {
        e.preventDefault();
        host.Pasted(e.clipboardData.getData('text/plain'));
        const key = pasting ?? { code: 'KeyV', key: 'v', repeat: false, ctrlKey: true };
        pasting = null;
        host.Key(key.code, key.key, true, key.repeat, modifiers(key));
    });

    typing.addEventListener('input', e => {
        if (e.isComposing) return;
        if (typing.value) host.TextTyped(typing.value);
        typing.value = '';
    });
    typing.addEventListener('compositionupdate', e => host.TextComposing(e.data));
    typing.addEventListener('compositionend', e => {
        host.TextComposing('');
        if (e.data) host.TextTyped(e.data);
        typing.value = '';
    });
}

// ──── Measurements ────

function median(values) {
    const sorted = [...values].sort((a, b) => a - b);
    return +(sorted[sorted.length >> 1] ?? 0).toFixed(2);
}
const at = (values, share) => +([...values].sort((a, b) => a - b)[Math.floor(values.length * share)] ?? 0).toFixed(2);

async function measure(gl) {
    const info = gl.getExtension('WEBGL_debug_renderer_info');
    const result = {
        kind: 'page', show: query.get('show') ?? 'fluent', size: `${canvas.width}x${canvas.height}`,
        browser: navigator.userAgent.match(/(Edg|Chrome|Firefox)\/[\d.]+/g)?.at(-1),
        card: info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : '?',
    };
    const nextFrame = () => new Promise(requestAnimationFrame);
    let last = await nextFrame();
    const run = async (count, before) => {
        const drawing = [], between = [];
        let drew = 0;
        for (let i = 0; i < count; i++) {
            const now = await nextFrame();
            before?.(i);
            const start = performance.now();
            if (host.Frame(now - last, false)) drew++;
            drawing.push(performance.now() - start);
            between.push(now - last);
            last = now;
        }
        return { drew, median: median(drawing), p95: at(drawing, 0.95), max: at(drawing, 0.999), between: median(between), between99: at(between, 0.99) };
    };
    await run(60);
    result.start = times;
    host.PointerMove(700, 500, 0, 0, 0);
    await run(60, i => host.Wheel(700, 500, 0, -1, 0));   // Warms up.
    result.scroll = await run(300, i => host.Wheel(700, 500, 0, (i % 200) < 100 ? -1 : 1, 0));
    await run(60);
    result.idle = await run(120);
    result.memoryMB = Math.round(runtime.Module.HEAPU8.length / 1048576);
    await post(result);
}

async function post(result) {
    console.log(JSON.stringify(result));
    document.title = 'measured';
    await fetch('/result', { method: 'POST', body: JSON.stringify(result) }).catch(() => {});
}
