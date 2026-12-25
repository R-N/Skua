// Worker that owns the socket to the client. Calls are handed to the page through shared memory, so
// that the page can pick up the next one without returning to its event loop. There it would wait for
// the game to finish a frame, limiting scripts to about one call per frame.

let state, bytes, socket;
const encoder = new TextEncoder();
const waiting = [];

function handOver() {
    if (waiting.length === 0 || Atomics.load(state, 0) !== 0)
        return;
    const call = encoder.encode(waiting[0]);
    if (call.length > bytes.length) {
        postMessage(waiting.shift());
        return;
    }
    waiting.shift();
    bytes.set(call);
    state[1] = call.length;
    Atomics.store(state, 0, 1);
    postMessage("call");
}

onmessage = ({ data }) => {
    if (typeof data === "string") {
        socket.send(data);
        // Every answer means the page has emptied the shared memory.
        handOver();
        return;
    }
    state = new Int32Array(data.memory, 0, 2);
    bytes = new Uint8Array(data.memory, 8);
    socket = new WebSocket(data.url);
    socket.onopen = () => postMessage("open");
    socket.onclose = () => postMessage("close");
    socket.onmessage = message => {
        waiting.push(message.data);
        handOver();
    };
};
