let protoRoot = null;
let WsMessage = null;
let socket = null;

init();

async function init() {
    try {
        const response = await fetch('/user-info');
        if (response.ok) {
            const data = await response.json();
            document.getElementById('status').innerText = 'Authenticated';
            document.getElementById('user-name').innerText = data.name;
            document.getElementById('user-id').innerText = data.claims.find(c => c.type === 'sub')?.value || 'N/A';
            document.getElementById('user-actions').style.display = 'block';
            document.getElementById('guest-actions').style.display = 'none';
            
            await initWebSocket();
        } else {
            document.getElementById('status').innerText = 'Not Authenticated';
            document.getElementById('guest-actions').style.display = 'block';
        }
    } catch (e) {
        document.getElementById('status').innerText = 'Error checking auth status';
    }
}

async function initWebSocket() {
    // Load Protobuf
    const root = await protobuf.load("/messages.proto");
    protoRoot = root;
    WsMessage = root.lookupType("BinanceStream.WsMessage");

    const protocol = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
    const wsUrl = `${protocol}//${window.location.host}/ws`;
    
    socket = new WebSocket(wsUrl);
    socket.binaryType = "arraybuffer";

    socket.onopen = () => {
        console.log("WebSocket connected");
    };

    socket.onmessage = async (event) => {
        const buffer = new Uint8Array(event.data);
        const message = WsMessage.decode(buffer);
        
        if (message.update) {
            updatePriceTable(message.update);
        }
    };

    socket.onclose = () => {
        console.log("WebSocket disconnected. Retrying...");
        setTimeout(initWebSocket, 5000);
    };

    document.getElementById('subscribe-btn').onclick = () => {
        const symbol = document.getElementById('symbol-select').value;
        subscribe(symbol);
    };
}

function subscribe(symbol) {
    if (!socket || socket.readyState !== WebSocket.OPEN) return;

    const payload = {
        subscribe: {
            symbols: [symbol]
        }
    };

    const errMsg = WsMessage.verify(payload);
    if (errMsg) throw Error(errMsg);

    const message = WsMessage.create(payload);
    const buffer = WsMessage.encode(message).finish();
    socket.send(buffer);
    
    console.log(`Subscribed to ${symbol}`);
}

function updatePriceTable(update) {
    const tbody = document.getElementById('price-body');
    let row = document.getElementById(`row-${update.symbol}`);
    
    if (!row) {
        row = document.createElement('tr');
        row.id = `row-${update.symbol}`;
        row.innerHTML = `
            <td>${update.symbol}</td>
            <td class="price">--</td>
            <td class="time">--</td>
        `;
        tbody.appendChild(row);
    }
    
    const priceEl = row.querySelector('.price');
    const oldPrice = parseFloat(priceEl.innerText);
    const newPrice = parseFloat(update.price);
    
    priceEl.innerText = newPrice.toFixed(2);
    priceEl.className = 'price ' + (newPrice > oldPrice ? 'up' : 'down');
    
    row.querySelector('.time').innerText = new Date().toLocaleTimeString();
}

function toggleInfo() {
    const box = document.getElementById('info-box');
    box.style.display = box.style.display === 'none' ? 'block' : 'none';
}
