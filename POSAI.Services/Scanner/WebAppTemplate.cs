namespace POSAI.Services.Scanner;

public static class WebAppTemplate
{
    public static string GetHtml(string localIp, int port)
    {
        return $@"<!DOCTYPE html>
<html lang=""en"">
<head>
    <meta charset=""UTF-8"">
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no"">
    <title>POSAI Mobile Scanner</title>
    <style>
        :root {{
            --bg-color: #0f172a;
            --surface-color: #1e293b;
            --primary-color: #3b82f6;
            --secondary-color: #8b5cf6;
            --text-main: #f8fafc;
            --text-muted: #94a3b8;
            --glass-bg: rgba(30, 41, 59, 0.7);
            --glass-border: rgba(255, 255, 255, 0.1);
        }}
        * {{ box-sizing: border-box; margin: 0; padding: 0; font-family: 'Segoe UI', system-ui, sans-serif; }}
        body {{
            background-color: var(--bg-color);
            color: var(--text-main);
            display: flex;
            flex-direction: column;
            height: 100vh;
            overflow: hidden;
        }}
        header {{
            background: var(--glass-bg);
            backdrop-filter: blur(10px);
            border-bottom: 1px solid var(--glass-border);
            padding: 15px 20px;
            display: flex;
            justify-content: space-between;
            align-items: center;
            z-index: 10;
        }}
        .logo {{ font-weight: 700; font-size: 1.2rem; background: linear-gradient(90deg, var(--primary-color), var(--secondary-color)); -webkit-background-clip: text; -webkit-text-fill-color: transparent; }}
        .user-badge {{ font-size: 0.85rem; padding: 4px 12px; background: rgba(59, 130, 246, 0.2); border: 1px solid rgba(59, 130, 246, 0.4); border-radius: 20px; }}
        main {{
            flex: 1;
            position: relative;
            display: flex;
            flex-direction: column;
            align-items: center;
            justify-content: center;
            padding: 20px;
        }}
        .video-container {{
            position: relative;
            width: 100%;
            max-width: 500px;
            aspect-ratio: 3/4;
            border-radius: 24px;
            overflow: hidden;
            box-shadow: 0 20px 40px rgba(0,0,0,0.5);
            background: #000;
        }}
        video {{ width: 100%; height: 100%; object-fit: cover; }}
        .scan-overlay {{
            position: absolute; top: 0; left: 0; right: 0; bottom: 0;
            border: 2px solid rgba(255,255,255,0.1);
            border-radius: 24px;
            pointer-events: none;
        }}
        .scan-line {{
            display: none;
        }}
        .controls {{
            width: 100%; max-width: 500px; display: grid; grid-template-columns: 1fr 1fr; gap: 15px; margin-top: 25px;
        }}
        button {{
            background: var(--surface-color); color: var(--text-main); border: 1px solid var(--glass-border);
            padding: 16px; border-radius: 16px; font-weight: 600; font-size: 1rem;
            cursor: pointer; transition: all 0.2s; display: flex; flex-direction: column; align-items: center; gap: 8px;
        }}
        button:active {{ transform: scale(0.96); }}
        .btn-cart {{ background: linear-gradient(135deg, #2563eb, #1d4ed8); border-color: #3b82f6; }}
        .btn-assistant {{ background: linear-gradient(135deg, #7c3aed, #6d28d9); border-color: #8b5cf6; }}
        .icon {{ font-size: 1.5rem; }}
        
        /* Loader */
        #loader {{ display: none; position: absolute; inset: 0; background: rgba(15, 23, 42, 0.8); backdrop-filter: blur(5px); z-index: 50; flex-direction: column; align-items: center; justify-content: center; }}
        .spinner {{ width: 40px; height: 40px; border: 4px solid rgba(255,255,255,0.1); border-left-color: var(--primary-color); border-radius: 50%; animation: spin 1s linear infinite; }}
        @keyframes spin {{ to {{ transform: rotate(360deg); }} }}
        #status-msg {{ margin-top: 15px; font-weight: 500; font-size: 0.9rem; }}
    </style>
</head>
<body>
    <header>
        <div class=""logo"">POSAI Scanner</div>
        <div class=""user-badge"" id=""user-badge"">👤 Unknown</div>
    </header>
    <main>
        <div class=""video-container"" id=""preview-container"">
            <div style=""display:flex; height:100%; align-items:center; justify-content:center; flex-direction:column; color:var(--text-muted);"">
                <span style=""font-size: 4rem; margin-bottom: 20px;"">📷</span>
                <p id=""connection-status"">Ready to scan invoices</p>
            </div>
            <div id=""loader"">
                <div class=""spinner""></div>
                <div id=""status-msg"">Uploading...</div>
            </div>
        </div>
        <input type=""file"" id=""cameraInput"" accept=""image/*"" capture=""environment"" style=""opacity:0; position:absolute; z-index:-1; width:1px; height:1px;"" />

        <div class=""controls"">
            <button class=""btn-cart"" onclick=""openCamera('Cart')"">
                <span class=""icon"">🛒</span> Scan to Cart
            </button>
            <button class=""btn-assistant"" onclick=""openCamera('Assistant')"">
                <span class=""icon"">✨</span> Scan to Assistant
            </button>
        </div>
    </main>

    <script>
        const loader = document.getElementById('loader');
        const statusMsg = document.getElementById('status-msg');
        const connectionStatus = document.getElementById('connection-status');
        const cameraInput = document.getElementById('cameraInput');
        let currentDestination = 'Cart';
        
        const urlParams = new URLSearchParams(window.location.search);
        const managerUsername = urlParams.get('manager') || 'Admin';
        document.getElementById('user-badge').innerText = '👤 ' + managerUsername;

        // Ping Desktop to show connection is successful and keep active status
        async function pingDesktop() {{
            try {{
                const response = await fetch('/ping', {{ method: 'GET' }});
                if (response.ok) {{
                    connectionStatus.innerText = 'Connected to POSAI Desktop!';
                    connectionStatus.style.color = '#4ade80';
                    connectionStatus.style.fontWeight = 'bold';
                }}
            }} catch(e) {{ }}
        }}
        window.onload = () => {{
            pingDesktop();
            setInterval(pingDesktop, 3000);
        }};

        function openCamera(destination) {{
            currentDestination = destination;
            cameraInput.click();
        }}

        async function compressImage(file) {{
            return new Promise((resolve) => {{
                // Safety timeout: if image processing stalls for >2s, return raw file
                const timeout = setTimeout(() => resolve(file), 2000);

                try {{
                    const img = new Image();
                    img.onload = () => {{
                        clearTimeout(timeout);
                        try {{
                            const canvas = document.createElement('canvas');
                            let width = img.width;
                            let height = img.height;
                            const maxDim = 1280;
                            if (width > maxDim || height > maxDim) {{
                                if (width > height) {{
                                    height = Math.round((height * maxDim) / width);
                                    width = maxDim;
                                }} else {{
                                    width = Math.round((width * maxDim) / height);
                                    height = maxDim;
                                }}
                            }}
                            canvas.width = width;
                            canvas.height = height;
                            const ctx = canvas.getContext('2d');
                            ctx.drawImage(img, 0, 0, width, height);
                            canvas.toBlob((blob) => resolve(blob || file), 'image/jpeg', 0.85);
                        }} catch (e) {{
                            resolve(file);
                        }}
                    }};
                    img.onerror = () => {{
                        clearTimeout(timeout);
                        resolve(file);
                    }};
                    img.src = URL.createObjectURL(file);
                }} catch (err) {{
                    clearTimeout(timeout);
                    resolve(file);
                }}
            }});
        }}

        cameraInput.addEventListener('change', async (e) => {{
            const file = e.target.files && e.target.files[0];
            if (!file) return;

            // Show loader
            loader.style.display = 'flex';
            statusMsg.innerText = 'Preparing image...';

            try {{
                const blob = await compressImage(file);
                await sendToDesktop(blob, currentDestination);
            }} catch(err) {{
                alert('Upload failed: ' + err);
                loader.style.display = 'none';
            }}
            
            // reset input
            cameraInput.value = '';
        }});

        async function sendToDesktop(blob, destination) {{
            statusMsg.innerText = `Sending photo to ${{destination}}...`;
            try {{
                const url = '/scanner?destination=' + encodeURIComponent(destination) + '&manager=' + encodeURIComponent(managerUsername);
                const response = await fetch(url, {{
                    method: 'POST',
                    headers: {{
                        'Content-Type': 'application/octet-stream',
                        'X-Target-Destination': destination,
                        'X-Manager-Username': managerUsername
                    }},
                    body: blob
                }});
                
                if (response.ok) {{
                    statusMsg.innerText = '✅ Sent! Processing on Desktop...';
                    setTimeout(() => {{ loader.style.display = 'none'; }}, 1500);
                }} else {{
                    throw new Error('Desktop returned status ' + response.status);
                }}
            }} catch (err) {{
                alert('Upload failed: ' + err.message);
                loader.style.display = 'none';
            }}
        }}
    </script>
</body>
</html>";
    }
}
