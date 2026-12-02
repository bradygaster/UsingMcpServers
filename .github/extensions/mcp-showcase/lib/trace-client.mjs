// Consumes the showcase server's wire trace (GET {serverUrl}_showcase/trace,
// see docs/canvas.md): SSE frames, reconnecting with Last-Event-ID. A 404 means
// the trace is off (it needs Development and Showcase:Trace:Enabled=true).

export function traceUrl(serverUrl) {
    return new URL("_showcase/trace", serverUrl).href;
}

/** Parses SSE text; returns complete frames and the unconsumed remainder. */
export function parseSse(buffer) {
    const frames = [];
    const parts = buffer.replace(/\r\n/g, "\n").split("\n\n");
    const rest = parts.pop();
    for (const part of parts) {
        const frame = { event: "message", data: "" };
        const data = [];
        for (const line of part.split("\n")) {
            if (!line || line.startsWith(":")) continue;
            const i = line.indexOf(":");
            const field = i < 0 ? line : line.slice(0, i);
            const value = i < 0 ? "" : line.slice(i + 1).replace(/^ /, "");
            if (field === "data") data.push(value);
            else if (field === "event") frame.event = value;
            else if (field === "id") frame.id = value;
        }
        if (data.length) {
            frame.data = data.join("\n");
            frames.push(frame);
        }
    }
    return { frames, rest };
}

/**
 * Follows the trace until stopped. Calls onEvent(traceEvent) per event and
 * onStatus({ status, detail }) with: connecting, live, disabled, error.
 */
export function followTrace({ serverUrl, onEvent, onStatus, lastEventId = 0, retryMs = 2000, fetchImpl = fetch }) {
    const controller = new AbortController();
    let lastId = lastEventId;
    let stopped = false;

    async function once() {
        onStatus({ status: "connecting", detail: traceUrl(serverUrl) });
        const headers = { Accept: "text/event-stream" };
        if (lastId) headers["Last-Event-ID"] = String(lastId);
        const res = await fetchImpl(traceUrl(serverUrl), { headers, signal: controller.signal });
        if (res.status === 404) {
            onStatus({
                status: "disabled",
                detail: "The server's wire trace is off. Run it in Development with --Showcase:Trace:Enabled=true.",
            });
            return;
        }
        if (!res.ok) throw new Error(`HTTP ${res.status}`);
        onStatus({ status: "live", detail: traceUrl(serverUrl) });
        const decoder = new TextDecoder();
        let buffer = "";
        for await (const chunk of res.body) {
            buffer += decoder.decode(chunk, { stream: true });
            const { frames, rest } = parseSse(buffer);
            buffer = rest;
            for (const frame of frames) {
                if (frame.event !== "trace") continue;
                let event;
                try {
                    event = JSON.parse(frame.data);
                } catch {
                    continue;
                }
                if (typeof event.seq === "number") lastId = Math.max(lastId, event.seq);
                onEvent(event);
            }
        }
    }

    const done = (async () => {
        while (!stopped) {
            try {
                await once();
            } catch (error) {
                if (stopped) break;
                onStatus({ status: "error", detail: error.cause?.code ?? error.message });
            }
            if (stopped) break;
            await new Promise((ok) => {
                const timer = setTimeout(ok, retryMs);
                controller.signal.addEventListener("abort", () => (clearTimeout(timer), ok()), { once: true });
            });
        }
    })();

    return {
        stop() {
            stopped = true;
            controller.abort();
            return done;
        },
    };
}
