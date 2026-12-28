/**
 * Larrat Audio Recorder, Crypto Utilities & Blazor Interop
 */

function uint8ArrayToBase64(bytes) {
    let binary = '';
    const chunkSize = 0x8000;
    for (let i = 0; i < bytes.length; i += chunkSize) {
        const chunk = bytes.subarray(i, i + chunkSize);
        binary += String.fromCharCode.apply(null, chunk);
    }
    return btoa(binary);
}

const LarratAudioRecorder = (() => {
    let mediaRecorder = null;
    let audioChunks = [];
    let startTime = null;

    async function start() {
        const stream = await navigator.mediaDevices.getUserMedia({
            audio: {
                echoCancellation: true,
                noiseSuppression: true
            }
        });
        audioChunks = [];
        startTime = Date.now();

        const mimeType = MediaRecorder.isTypeSupported('audio/webm;codecs=opus')
            ? 'audio/webm;codecs=opus'
            : MediaRecorder.isTypeSupported('audio/ogg;codecs=opus')
                ? 'audio/ogg;codecs=opus'
                : 'audio/webm';

        mediaRecorder = new MediaRecorder(stream, { mimeType, audioBitsPerSecond: 32000 });
        mediaRecorder.ondataavailable = e => {
            if (e.data.size > 0) audioChunks.push(e.data);
        };
        mediaRecorder.start(250);

        return {
            mimeType,
            getElapsedSeconds: () => Math.floor((Date.now() - startTime) / 1000)
        };
    }

    function stop() {
        return new Promise((resolve) => {
            if (!mediaRecorder) { resolve(null); return; }

            mediaRecorder.onstop = () => {
                const blob = new Blob(audioChunks, { type: mediaRecorder.mimeType });
                const duration = (Date.now() - startTime) / 1000;
                mediaRecorder.stream.getTracks().forEach(t => t.stop());
                mediaRecorder = null;
                audioChunks = [];
                resolve({ blob, duration });
            };

            mediaRecorder.stop();
        });
    }

    function cancel() {
        if (!mediaRecorder) return;
        mediaRecorder.stream.getTracks().forEach(t => t.stop());
        mediaRecorder = null;
        audioChunks = [];
    }

    function isRecording() {
        return mediaRecorder?.state === 'recording';
    }

    function blobToFile(blob, filename = 'audio.webm') {
        return new File([blob], filename, { type: blob.type });
    }

    return { start, stop, cancel, isRecording, blobToFile };
})();

window.LarratAudioRecorder = LarratAudioRecorder;

const LarratCrypto = (() => {
    async function deriveKey(secret, conversationId) {
        const encoder = new TextEncoder();
        const keyMaterial = await crypto.subtle.importKey(
            'raw',
            encoder.encode(secret),
            { name: 'HKDF' },
            false,
            ['deriveKey']
        );

        const info = encoder.encode(`larrat-chat-${conversationId}`);
        const salt = await crypto.subtle.digest('SHA-256', encoder.encode('larrat-salt-v1'));

        return await crypto.subtle.deriveKey(
            { name: 'HKDF', hash: 'SHA-256', salt, info },
            keyMaterial,
            { name: 'AES-GCM', length: 256 },
            false,
            ['encrypt', 'decrypt']
        );
    }

    async function encrypt(plainText, key) {
        const encoder = new TextEncoder();
        const iv = crypto.getRandomValues(new Uint8Array(12));

        const cipherBuffer = await crypto.subtle.encrypt(
            { name: 'AES-GCM', iv, tagLength: 128 },
            key,
            encoder.encode(plainText)
        );

        const cipherArray = new Uint8Array(cipherBuffer);
        const cipherText = cipherArray.subarray(0, cipherArray.length - 16);
        const authTag = cipherArray.subarray(cipherArray.length - 16);

        return {
            cipherText: uint8ArrayToBase64(cipherText),
            iv: uint8ArrayToBase64(iv),
            authTag: uint8ArrayToBase64(authTag)
        };
    }

    async function decrypt(cipherTextB64, ivB64, authTagB64, key) {
        const cipherBytes = Uint8Array.from(atob(cipherTextB64), c => c.charCodeAt(0));
        const iv = Uint8Array.from(atob(ivB64), c => c.charCodeAt(0));
        const authTag = Uint8Array.from(atob(authTagB64), c => c.charCodeAt(0));

        const combined = new Uint8Array(cipherBytes.length + authTag.length);
        combined.set(cipherBytes);
        combined.set(authTag, cipherBytes.length);

        const plainBuffer = await crypto.subtle.decrypt(
            { name: 'AES-GCM', iv, tagLength: 128 },
            key,
            combined
        );

        return new TextDecoder().decode(plainBuffer);
    }

    return { deriveKey, encrypt, decrypt };
})();

window.LarratCrypto = LarratCrypto;

window.LarratInterop = {
    focusElement: (elementId) => {
        document.getElementById(elementId)?.focus();
    },

    scrollToBottom: (elementId) => {
        const el = document.getElementById(elementId);
        if (el) el.scrollTop = el.scrollHeight;
    },

    copyToClipboard: async (text) => {
        await navigator.clipboard.writeText(text);
    },

    navigateTo: (url) => {
        window.location.href = url;
    },

    // Requisições de autenticação usando cookies HttpOnly
    authPost: async (url, payload) => {
        const response = await fetch(url, {
            method: 'POST',
            credentials: 'include',
            headers: { 'Content-Type': 'application/json' },
            body: payload ? JSON.stringify(payload) : null
        });

        let data = null;
        try {
            data = await response.json();
        } catch {
            data = null;
        }

        return {
            ok: response.ok,
            status: response.status,
            error: data?.error ?? null
        };
    },

    // Upload direto via XHR (evita trafegar arquivos pelo WebSocket do Blazor)
    uploadFile: (inputId, dotNetRef) => {
        return new Promise((resolve) => {
            const input = document.getElementById(inputId);
            if (!input || !input.files || input.files.length === 0) {
                resolve({ ok: false, error: 'Nenhum arquivo selecionado.' });
                return;
            }

            const file = input.files[0];
            const formData = new FormData();
            formData.append('file', file);

            const xhr = new XMLHttpRequest();
            xhr.open('POST', '/api/files/upload', true);
            xhr.withCredentials = true;

            xhr.upload.onprogress = (evt) => {
                if (evt.lengthComputable && dotNetRef) {
                    const pct = Math.round((evt.loaded / evt.total) * 100);
                    dotNetRef.invokeMethodAsync('OnUploadProgress', pct, file.name).catch(() => {});
                }
            };

            xhr.onload = () => {
                input.value = '';
                try {
                    const data = JSON.parse(xhr.responseText || '{}');
                    if (xhr.status >= 200 && xhr.status < 300) {
                        resolve({
                            ok: true,
                            id: data.id,
                            fileName: data.fileName,
                            contentType: data.contentType,
                            sizeBytes: data.sizeBytes,
                            category: data.category
                        });
                    } else {
                        resolve({ ok: false, error: data.error || `Falha no upload (${xhr.status}).` });
                    }
                } catch {
                    resolve({ ok: false, error: `Falha no upload (${xhr.status}).` });
                }
            };

            xhr.onerror = () => {
                input.value = '';
                resolve({ ok: false, error: 'Erro de rede no upload.' });
            };

            xhr.send(formData);
        });
    },

    startRecording: () => LarratAudioRecorder.start(),

    stopAndUploadRecording: async () => {
        const result = await LarratAudioRecorder.stop();
        if (!result || !result.blob || result.blob.size === 0) {
            return { ok: false, error: 'Gravação vazia.' };
        }

        const ext = result.blob.type.includes('ogg') ? 'ogg' : 'webm';
        const file = LarratAudioRecorder.blobToFile(result.blob, `audio-${Date.now()}.${ext}`);
        const formData = new FormData();
        formData.append('file', file);

        const response = await fetch('/api/files/upload', {
            method: 'POST',
            credentials: 'include',
            body: formData
        });

        let data = {};
        try { data = await response.json(); } catch { /* noop */ }

        if (!response.ok) {
            return { ok: false, error: data.error || 'Erro ao enviar áudio.' };
        }

        return {
            ok: true,
            id: data.id,
            fileName: data.fileName,
            contentType: data.contentType,
            sizeBytes: data.sizeBytes,
            category: data.category || 'Audio',
            duration: result.duration
        };
    },

    cancelRecording: () => LarratAudioRecorder.cancel(),
    isRecording: () => LarratAudioRecorder.isRecording(),

    // WebRTC (SignalR criado no próprio JS)
    joinVoiceRoom: (roomId, withVideo, iceServers) => LarratWebRTC.joinRoom(roomId, withVideo, iceServers),
    leaveVoiceRoom: () => LarratWebRTC.leaveRoom(),
    toggleMute: () => LarratWebRTC.toggleMute(),
    toggleVideo: () => LarratWebRTC.toggleVideo(),
    startScreenShare: () => LarratWebRTC.startScreenShare(),
    stopScreenShare: () => LarratWebRTC.stopScreenShare(),
    attachLocalCamera: (videoElId) => LarratWebRTC.attachLocalCamera(videoElId),
    attachRemoteCamera: (userId, videoElId) => LarratWebRTC.attachRemoteCamera(userId, videoElId),
    attachWatchStream: (userId, videoElId, isLocal) => LarratWebRTC.attachWatchStream(userId, videoElId, isLocal),
    detachWatchStream: (videoElId) => LarratWebRTC.detachWatchStream(videoElId),
    createSubRoom: (name) => LarratWebRTC.createSubRoom(name),

    // Modo hardware fraco (low-spec CSS)
    setLowSpecMode: (enabled) => {
        document.body.classList.toggle('low-spec', !!enabled);
        try { localStorage.setItem('larrat_low_spec', enabled ? '1' : '0'); } catch { /* noop */ }
    },

    getLowSpecMode: () => {
        try {
            const enabled = localStorage.getItem('larrat_low_spec') === '1';
            document.body.classList.toggle('low-spec', enabled);
            return enabled;
        } catch {
            return false;
        }
    }
};
