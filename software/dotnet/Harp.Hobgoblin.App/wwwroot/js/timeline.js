const plots = new WeakMap();
const historySeconds = 32;
const leftGutter = 82;
const rightGutter = 14;
const inputPins = [2, 3, 12, 13, 14];
const outputPins = [15, 16, 17, 18, 19, 20, 21, 22];
const adcColors = ["#169bce", "#a27be3", "#d28216"];

function newHistory() {
    return {
        latest: null,
        analog: [],
        inputs: [],
        outputs: [],
        pulses: outputPins.map(() => []),
        cuts: outputPins.map(() => [])
    };
}

export function attach(root) {
    const canvas = root.querySelector("canvas");
    const plot = {
        root, canvas,
        live: newHistory(), frozen: null, version: -1,
        seconds: 10, adc: [true, true, true], inputs: true, outputs: true
    };
    plot.pointer = new AbortController();
    const pointerOptions = { signal: plot.pointer.signal };
    canvas.addEventListener("pointermove", event => {
        const bounds = canvas.getBoundingClientRect();
        const x = event.clientX - bounds.left;
        const visible = event.pointerType !== "touch" && x >= leftGutter && x <= bounds.width - rightGutter;
        root.toggleAttribute("data-cursor", visible);
        if (visible) root.style.setProperty("--cursor-x", x + "px");
    }, pointerOptions);
    canvas.addEventListener("pointerleave", () => root.removeAttribute("data-cursor"), pointerOptions);
    plot.resize = new ResizeObserver(() => draw(plot));
    plot.resize.observe(root);
    plot.theme = new MutationObserver(() => draw(plot));
    plot.theme.observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });
    plots.set(root, plot);
    draw(plot);
}

export function detach(root) {
    const plot = plots.get(root);
    if (!plot) return;
    plot.resize.disconnect();
    plot.theme.disconnect();
    plot.pointer.abort();
    plots.delete(root);
}

export function setView(root, seconds, adc, inputs, outputs, paused) {
    const plot = plots.get(root);
    Object.assign(plot, { seconds, adc, inputs, outputs });
    if (paused && !plot.frozen) {
        const data = plot.live;
        plot.frozen = {
            latest: data.latest,
            analog: data.analog.slice(),
            inputs: data.inputs.slice(),
            outputs: data.outputs.slice(),
            pulses: data.pulses.map(lane => lane.slice()),
            cuts: data.cuts.map(lane => lane.slice())
        };
    }
    if (!paused) plot.frozen = null;
    draw(plot);
}

function lowerBound(points, time, afterEqual = false) {
    let low = 0;
    let high = points.length;
    while (low < high) {
        const middle = Math.floor((low + high) / 2);
        if (points[middle].time < time || (afterEqual && points[middle].time === time)) low = middle + 1;
        else high = middle;
    }
    return low;
}

function insert(points, point) {
    if (!points.length || point.time >= points.at(-1).time) points.push(point);
    else points.splice(lowerBound(points, point.time), 0, point);
}

function prune(points, time, limit, carryBaseline = false) {
    const expired = lowerBound(points, time) - (carryBaseline ? 1 : 0);
    const remove = Math.max(0, expired, points.length - limit);
    if (remove) points.splice(0, remove);
}

export function append(root, version, batch) {
    const plot = plots.get(root);
    if (plot.version !== version) {
        plot.live = newHistory();
        plot.frozen = null;
        plot.version = version;
    }
    const history = plot.live;
    for (const point of batch) {
        history.latest = Math.max(history.latest ?? point.time, point.time);
        if (point.kind === "analog") insert(history.analog, point);
        else if (point.kind === "inputs") insert(history.inputs, point);
        else if (point.kind === "outputs") insert(history.outputs, point);
        else {
            const lanes = point.kind === "pulse" ? history.pulses : history.cuts;
            const channel = Math.log2(point.a);
            insert(lanes[channel], point);
        }
    }
    const cutoff = history.latest - historySeconds;
    prune(history.analog, cutoff, 9_000, true);
    prune(history.inputs, cutoff, 65_536, true);
    prune(history.outputs, cutoff, 4_096, true);
    for (const [channel, lane] of history.pulses.entries()) {
        prune(lane, cutoff, 135_000, true);
        const earliestPulse = lane[0]?.time ?? cutoff;
        prune(history.cuts[channel], Math.min(cutoff, earliestPulse), 4_096);
    }
    if (!plot.frozen) draw(plot);
}

function draw(plot) {
    const width = plot.root.clientWidth;
    if (width === 0) return;
    const data = plot.frozen ?? plot.live;
    const showAdc = plot.adc.some(Boolean);
    const left = leftGutter;
    const right = width - rightGutter;
    if (right <= left) return;
    const groups = [];
    let y = 8;
    for (const [visible, name, contentHeight] of [
        [showAdc, "Analog", 116],
        [plot.inputs, "Digital in", inputPins.length * 18],
        [plot.outputs, "Digital out", outputPins.length * 18]
    ]) {
        if (!visible) continue;
        groups.push({ name, y, contentHeight, bottom: y + 28 + contentHeight });
        y += 36 + contentHeight;
    }
    const height = Math.max(64, y + 25);
    const ratio = window.devicePixelRatio || 1;
    const { canvas } = plot;
    if (canvas.width !== Math.round(width * ratio) || canvas.height !== Math.round(height * ratio)) {
        canvas.style.height = height + "px";
        canvas.width = Math.round(width * ratio);
        canvas.height = Math.round(height * ratio);
    }
    const ctx = canvas.getContext("2d");
    ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
    ctx.clearRect(0, 0, width, height);
    const theme = getComputedStyle(plot.root);
    const grid = theme.getPropertyValue("--border").trim();
    const muted = theme.getPropertyValue("--muted").trim();
    const panel = theme.getPropertyValue("--surface").trim();
    const signal = theme.getPropertyValue("--brand-text").trim();
    const axisFont = "500 11px " + theme.fontFamily;
    ctx.textBaseline = "middle";

    const span = right - left;
    const end = data.latest ?? 0;
    const start = end - plot.seconds;
    const toX = time => left + (time - start) * span / plot.seconds;
    const tickStep = plot.seconds === 30 ? (span < 420 ? 10 : 5) : span < 420 ? 2 : 1;

    for (const group of groups) {
        ctx.beginPath();
        ctx.roundRect(12, group.y, width - 24, group.bottom - group.y, 8);
        ctx.fillStyle = panel;
        ctx.fill();
        ctx.fillStyle = muted;
        ctx.font = "650 12px " + theme.fontFamily;
        ctx.textAlign = "left";
        ctx.fillText(group.name, 22, group.y + 14);
    }

    ctx.font = axisFont;
    for (let offset = Math.floor(plot.seconds / tickStep) * tickStep; offset >= 0; offset -= tickStep) {
        const x = toX(end - offset);
        ctx.strokeStyle = grid;
        ctx.setLineDash([2, 4]);
        ctx.beginPath();
        for (const group of groups) {
            ctx.moveTo(x, group.y + 25);
            ctx.lineTo(x, group.bottom - 4);
        }
        ctx.stroke();
        ctx.setLineDash([]);
        if (data.latest !== null) {
            ctx.fillStyle = muted;
            ctx.textAlign = offset === 0 ? "right" : offset === plot.seconds ? "left" : "center";
            ctx.fillText(offset === 0 ? "0 s" : "−" + offset + " s", x, height - 12);
        }
    }

    for (const group of groups) {
        const top = group.y + 28;
        ctx.textAlign = "right";
        if (group.name === "Analog") {
            const toY = value => top + 6 + (group.contentHeight - 18) * (1 - value / 4095);
            for (const value of [4095, 2048, 0]) {
                ctx.fillStyle = muted;
                ctx.fillText(String(value), left - 10, toY(value));
                horizontal(ctx, grid, left, right, toY(value));
            }
            ctx.save();
            ctx.beginPath();
            ctx.rect(left, top, span, group.contentHeight);
            ctx.clip();
            for (const [index, field] of ["a", "b", "c"].entries()) {
                if (plot.adc[index]) drawAnalog(ctx, data.analog, field, start, toX, toY, adcColors[index]);
            }
            ctx.restore();
        } else if (group.name === "Digital in") {
            const first = Math.max(0, lowerBound(data.inputs, start) - 1);
            drawDigital(ctx, inputPins, left, right, top - 3, toX, grid, muted, signal,
                bit => inputSteps(data.inputs, first, bit));
        } else {
            drawDigital(ctx, outputPins, left, right, top - 3, toX, grid, muted, signal,
                (bit, channel) => outputSteps(data.outputs, data.pulses[channel], data.cuts[channel], bit, start, end));
        }
    }

    if (data.latest === null) {
        ctx.textAlign = "center";
        ctx.fillStyle = muted;
        ctx.fillText("Waiting for device events", (left + right) / 2, Math.max(18, (height - 20) / 2));
    }

}

function horizontal(ctx, color, left, right, y) {
    ctx.strokeStyle = color;
    ctx.beginPath();
    ctx.moveTo(left, y);
    ctx.lineTo(right, y);
    ctx.stroke();
}

function drawAnalog(ctx, points, field, start, toX, toY, color) {
    let index = lowerBound(points, start);
    if (index > 0 && start - points[index - 1].time < 0.1) index--;
    ctx.strokeStyle = color;
    ctx.lineWidth = 1.6;
    ctx.lineJoin = "round";
    ctx.beginPath();
    let previousTime = -Infinity;
    while (index < points.length) {
        const first = points[index++];
        const x = Math.round(toX(first.time));
        let min = first[field];
        let max = min;
        let last = first;
        while (index < points.length && Math.round(toX(points[index].time)) === x &&
               points[index].time - last.time <= 0.1) {
            last = points[index++];
            min = Math.min(min, last[field]);
            max = Math.max(max, last[field]);
        }
        if (first.time - previousTime > 0.1) ctx.moveTo(x, toY(first[field]));
        else ctx.lineTo(x, toY(first[field]));
        ctx.lineTo(x, toY(min));
        ctx.lineTo(x, toY(max));
        ctx.lineTo(x, toY(last[field]));
        previousTime = last.time;
    }
    ctx.stroke();
    ctx.lineWidth = 1;
}

function* inputSteps(points, first, bit) {
    let prior;
    for (let i = first; i < points.length; i++) {
        const high = Boolean(points[i].a & bit);
        if (high === prior) continue;
        prior = high;
        yield { time: points[i].time, high };
    }
}

function drawDigital(ctx, pins, left, right, top, toX, grid, muted, signal, stepsForPin) {
    for (const [index, pin] of pins.entries()) {
        const y = top + index * 18 + 8;
        horizontal(ctx, grid, left, right, y + 6);
        ctx.fillStyle = muted;
        ctx.fillText("GP" + pin, left - 10, y);
        ctx.strokeStyle = signal;
        ctx.lineWidth = 1.4;
        ctx.beginPath();
        let prior = null;
        for (const step of stepsForPin(1 << index, index)) {
            const next = step.high === null ? null : y + (step.high ? -4 : 4);
            if (next === prior) continue;
            const x = Math.max(left, Math.round(toX(step.time)));
            if (prior !== null) ctx.lineTo(x, prior);
            if (next !== null) {
                if (prior === null) ctx.moveTo(x, next);
                else ctx.lineTo(x, next);
            }
            prior = next;
        }
        if (prior !== null) ctx.lineTo(right, prior);
        ctx.stroke();
        ctx.lineWidth = 1;
    }
}

// Combine sampled levels with intervals reconstructed from reported starts.
// Between reported pulses the baseline is low; a running line with reporting off has no baseline.
function outputSteps(samples, pulses, cuts, bit, start, end) {
    const edges = [];
    const firstPulse = Math.max(0, lowerBound(pulses, start) - 1);
    let cut = lowerBound(cuts, pulses[firstPulse]?.time ?? start, true);
    for (let i = firstPulse; i < pulses.length; i++) {
        const pulse = pulses[i];
        while (cut < cuts.length && cuts[cut].time <= pulse.time) cut++;
        const fallingEdge = Math.min(
            pulse.time + pulse.b / 1_000_000,
            pulses[i + 1]?.time ?? Infinity,
            cuts[cut]?.time ?? Infinity
        );
        if (fallingEdge <= start) continue;
        edges.push({ time: Math.max(pulse.time, start), high: true });
        if (fallingEdge <= end) edges.push({ time: fallingEdge, high: false });
    }

    const steps = [];
    let sampleIndex = lowerBound(samples, start);
    const before = samples[sampleIndex - 1];
    const level = point => point && (point.b & bit) ? Boolean(point.a & bit) : null;
    let baseline = level(before);
    let highPulse = false;
    let edgeIndex = 0;
    if (baseline !== null) steps.push({ time: start, high: baseline });
    while (sampleIndex < samples.length || edgeIndex < edges.length) {
        const time = Math.min(samples[sampleIndex]?.time ?? Infinity, edges[edgeIndex]?.time ?? Infinity);
        while (samples[sampleIndex]?.time === time) baseline = level(samples[sampleIndex++]);
        while (edges[edgeIndex]?.time === time) highPulse = edges[edgeIndex++].high;
        const high = highPulse ? true : baseline;
        if (high !== steps.at(-1)?.high) steps.push({ time, high });
    }
    return steps;
}
