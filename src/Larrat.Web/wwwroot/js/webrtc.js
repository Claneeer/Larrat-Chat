/**
 * Larrat WebRTC Engine
 * - Cria a conexão SignalR diretamente no browser
 * - Sem glare: apenas o recém-chegado inicia offers
 * - Câmera renderizada dentro do quadrado do usuário
 * - Transmissão de tela separada com opt-in "Assistir" (economia de CPU/GPU)
 */

const LarratWebRTC = (() => {
    const DEFAULT_ICE_SERVERS = [
        { urls: 'stun:stun.l.google.com:19302' },
        { urls: 'stun:stun1.l.google.com:19302' }
    ];

    let voiceHubConnection = null;
    let localStream = null;
    let screenStream = null;
    let currentRoomId = null;
    let iceServers = DEFAULT_ICE_SERVERS;
    let vadCleanup = null;
    let isLocalMuted = false;

    const peers = {}; // { userId: RTCPeerConnection }
    const remoteCameraStreams = {}; // { userId: MediaStream }
    const remoteScreenStreams = {}; // { userId: MediaStream }
    const remoteScreenStreamIds = {}; // { userId: string }
    const callbacks = {};

    function on(event, callback) {
        callbacks[event] = callback;
    }

    async function ensureHubConnected() {
        if (voiceHubConnection && voiceHubConnection.state === signalR.HubConnectionState.Connected) {
            return voiceHubConnection;
        }

        if (voiceHubConnection) {
            try { await voiceHubConnection.stop(); } catch { /* noop */ }
        }

        voiceHubConnection = new signalR.HubConnectionBuilder()
            .withUrl('/hubs/voice', { withCredentials: true })
            .withAutomaticReconnect()
            .build();

        voiceHubConnection.on('RoomParticipants', handleRoomParticipants);
        voiceHubConnection.on('ParticipantJoined', handleParticipantJoined);
        voiceHubConnection.on('ParticipantLeft', handleParticipantLeft);
        voiceHubConnection.on('ReceiveOffer', handleOffer);
        voiceHubConnection.on('ReceiveAnswer', handleAnswer);
        voiceHubConnection.on('ReceiveIceCandidate', handleIceCandidate);
        voiceHubConnection.on('ParticipantMuteChanged', (userId, isMuted) => {
            callbacks.onMuteChanged?.(userId, isMuted);
        });
        voiceHubConnection.on('ParticipantVideoChanged', (userId, isVideoEnabled) => {
            callbacks.onVideoChanged?.(userId, isVideoEnabled);
        });
        voiceHubConnection.on('ParticipantScreenShareChanged', (userId, isSharing, screenStreamId) => {
            if (isSharing && screenStreamId) {
                remoteScreenStreamIds[userId] = screenStreamId;
            } else {
                delete remoteScreenStreamIds[userId];
                delete remoteScreenStreams[userId];
            }
            callbacks.onScreenShareChanged?.(userId, isSharing);
        });
        voiceHubConnection.on('SubRoomCreated', (subRoom) => {
            callbacks.onSubRoomCreated?.(subRoom);
        });

        await voiceHubConnection.start();
        return voiceHubConnection;
    }

    async function getLocalMedia(audio = true, video = false) {
        const constraints = {
            audio: audio ? {
                echoCancellation: true,
                noiseSuppression: true,
                autoGainControl: true
            } : false,
            video: video ? {
                width: { ideal: 640, max: 640 },
                height: { ideal: 360, max: 360 },
                frameRate: { ideal: 15, max: 20 }
            } : false
        };

        localStream = await navigator.mediaDevices.getUserMedia(constraints);
        isLocalMuted = false;
        callbacks.onLocalStream?.(localStream);
        return localStream;
    }

    async function applyLowSpecBitrateLimits(pc) {
        try {
            const senders = pc.getSenders();
            for (const sender of senders) {
                if (!sender.track) continue;
                const params = sender.getParameters();
                if (!params.encodings || params.encodings.length === 0) params.encodings = [{}];
                if (sender.track.kind === 'video') {
                    params.encodings[0].maxBitrate = 400_000;
                    params.encodings[0].maxFramerate = 20;
                    await sender.setParameters(params);
                } else if (sender.track.kind === 'audio') {
                    params.encodings[0].maxBitrate = 32_000;
                    await sender.setParameters(params);
                }
            }
        } catch { /* opcional */ }
    }

    async function joinRoom(roomId, withVideo = false, customIceServers = null) {
        if (currentRoomId) await leaveRoom();
        if (Array.isArray(customIceServers) && customIceServers.length > 0) iceServers = customIceServers;
        currentRoomId = roomId;

        await getLocalMedia(true, withVideo);
        const hub = await ensureHubConnected();
        await hub.invoke('JoinVoiceRoom', roomId);

        if (vadCleanup) { vadCleanup(); vadCleanup = null; }
        vadCleanup = startVoiceActivityDetection(() => {});
    }

    async function leaveRoom() {
        const roomToLeave = currentRoomId;
        currentRoomId = null;

        if (vadCleanup) { vadCleanup(); vadCleanup = null; }

        if (screenStream) {
            screenStream.getTracks().forEach(t => t.stop());
            screenStream = null;
        }

        Object.entries(peers).forEach(([userId, pc]) => {
            pc.close();
            delete peers[userId];
            delete remoteCameraStreams[userId];
            delete remoteScreenStreams[userId];
            delete remoteScreenStreamIds[userId];
            removeRemoteMediaElement(userId);
            callbacks.onPeerLeft?.(userId);
        });

        if (localStream) {
            localStream.getTracks().forEach(t => t.stop());
            localStream = null;
        }

        if (voiceHubConnection) {
            if (roomToLeave && voiceHubConnection.state === signalR.HubConnectionState.Connected) {
                try { await voiceHubConnection.invoke('LeaveVoiceRoom', roomToLeave); } catch { /* noop */ }
            }
            try { await voiceHubConnection.stop(); } catch { /* noop */ }
            voiceHubConnection = null;
        }
    }

    async function toggleMute() {
        if (!localStream || !currentRoomId || !voiceHubConnection) return isLocalMuted;
        const audioTrack = localStream.getAudioTracks()[0];
        if (!audioTrack) return isLocalMuted;

        audioTrack.enabled = !audioTrack.enabled;
        isLocalMuted = !audioTrack.enabled;
        await voiceHubConnection.invoke('ToggleMute', currentRoomId, isLocalMuted);
        callbacks.onLocalMuteChanged?.(isLocalMuted);
        return isLocalMuted;
    }

    async function toggleVideo() {
        if (!localStream || !currentRoomId || !voiceHubConnection) return false;
        let videoTrack = localStream.getVideoTracks()[0];

        if (!videoTrack) {
            try {
                const camStream = await navigator.mediaDevices.getUserMedia({
                    video: {
                        width: { ideal: 640, max: 640 },
                        height: { ideal: 360, max: 360 },
                        frameRate: { ideal: 15, max: 20 }
                    }
                });
                videoTrack = camStream.getVideoTracks()[0];
                localStream.addTrack(videoTrack);

                for (const [peerId, pc] of Object.entries(peers)) {
                    pc.addTrack(videoTrack, localStream);
                    await applyLowSpecBitrateLimits(pc);
                    const offer = await pc.createOffer();
                    await pc.setLocalDescription(offer);
                    await voiceHubConnection.invoke('SendOffer', peerId, currentRoomId, offer.sdp);
                }

                await voiceHubConnection.invoke('ToggleVideo', currentRoomId, true);
                return true;
            } catch (err) {
                console.error('[Larrat WebRTC] Erro ao ativar câmera:', err);
                return false;
            }
        }

        videoTrack.enabled = !videoTrack.enabled;
        const isEnabled = videoTrack.enabled;
        await voiceHubConnection.invoke('ToggleVideo', currentRoomId, isEnabled);
        return isEnabled;
    }

    async function startScreenShare() {
        if (!currentRoomId || !voiceHubConnection) return false;
        try {
            screenStream = await navigator.mediaDevices.getDisplayMedia({
                video: { frameRate: { ideal: 15, max: 20 } }
            });
            const videoTrack = screenStream.getVideoTracks()[0];

            await voiceHubConnection.invoke('ToggleScreenShare', currentRoomId, true, screenStream.id);

            for (const [peerId, pc] of Object.entries(peers)) {
                pc.addTrack(videoTrack, screenStream);
                await applyLowSpecBitrateLimits(pc);
                const offer = await pc.createOffer();
                await pc.setLocalDescription(offer);
                await voiceHubConnection.invoke('SendOffer', peerId, currentRoomId, offer.sdp);
            }

            videoTrack.onended = () => stopScreenShare();
            return true;
        } catch (err) {
            console.error('[Larrat WebRTC] Erro no compartilhamento de tela:', err);
            return false;
        }
    }

    async function stopScreenShare() {
        if (!screenStream) return;
        const tracks = screenStream.getTracks();
        tracks.forEach(t => {
            t.stop();
            Object.values(peers).forEach(pc => {
                const sender = pc.getSenders().find(s => s.track === t);
                if (sender) {
                    try { pc.removeTrack(sender); } catch { /* noop */ }
                }
            });
        });
        screenStream = null;

        if (currentRoomId && voiceHubConnection?.state === signalR.HubConnectionState.Connected) {
            try { await voiceHubConnection.invoke('ToggleScreenShare', currentRoomId, false, null); } catch { /* noop */ }
        }
    }

    function attachLocalCamera(videoElementId) {
        const el = document.getElementById(videoElementId);
        if (!el || !localStream) return;
        el.srcObject = localStream;
        el.muted = true;
        el.play().catch(() => {});
    }

    function attachRemoteCamera(userId, videoElementId) {
        const el = document.getElementById(videoElementId);
        const stream = remoteCameraStreams[userId];
        if (!el || !stream) return;
        el.srcObject = stream;
        el.muted = true; // áudio já sai no elemento <audio>
        el.play().catch(() => {});
    }

    function attachWatchStream(userId, videoElementId, isLocal = false) {
        const el = document.getElementById(videoElementId);
        if (!el) return;
        const stream = isLocal ? screenStream : remoteScreenStreams[userId];
        if (!stream) return;
        el.srcObject = stream;
        el.muted = isLocal;
        el.play().catch(() => {});
    }

    function detachWatchStream(videoElementId) {
        const el = document.getElementById(videoElementId);
        if (!el) return;
        el.srcObject = null;
    }

    async function createSubRoom(name) {
        if (!currentRoomId || !voiceHubConnection) return;
        await voiceHubConnection.invoke('CreateSubRoom', currentRoomId, name);
    }

    async function handleRoomParticipants(roomId, participantUserIds) {
        for (const userId of participantUserIds) {
            if (userId) await createOfferFor(userId, roomId);
        }
    }

    function handleParticipantJoined(roomId, userId) {
        callbacks.onPeerJoined?.(userId);
    }

    function handleParticipantLeft(roomId, userId) {
        if (peers[userId]) {
            peers[userId].close();
            delete peers[userId];
        }
        delete remoteCameraStreams[userId];
        delete remoteScreenStreams[userId];
        delete remoteScreenStreamIds[userId];
        removeRemoteMediaElement(userId);
        callbacks.onPeerLeft?.(userId);
    }

    async function handleOffer(senderId, roomId, sdpOffer) {
        const pc = getOrCreatePeerConnection(senderId, roomId);
        await pc.setRemoteDescription(new RTCSessionDescription({ type: 'offer', sdp: sdpOffer }));
        const answer = await pc.createAnswer();
        await pc.setLocalDescription(answer);
        await applyLowSpecBitrateLimits(pc);
        await voiceHubConnection.invoke('SendAnswer', senderId, roomId, answer.sdp);
    }

    async function handleAnswer(senderId, roomId, sdpAnswer) {
        const pc = peers[senderId];
        if (pc) await pc.setRemoteDescription(new RTCSessionDescription({ type: 'answer', sdp: sdpAnswer }));
    }

    async function handleIceCandidate(senderId, roomId, candidateJson) {
        const pc = peers[senderId];
        if (!pc) return;
        try {
            const candidate = JSON.parse(candidateJson);
            await pc.addIceCandidate(new RTCIceCandidate(candidate));
        } catch (e) {
            console.warn('[Larrat WebRTC] ICE candidate inválido:', e);
        }
    }

    async function createOfferFor(targetUserId, roomId) {
        const pc = getOrCreatePeerConnection(targetUserId, roomId);
        const offer = await pc.createOffer();
        await pc.setLocalDescription(offer);
        await applyLowSpecBitrateLimits(pc);
        await voiceHubConnection.invoke('SendOffer', targetUserId, roomId, offer.sdp);
    }

    function getOrCreatePeerConnection(userId, roomId) {
        if (peers[userId]) return peers[userId];

        const pc = new RTCPeerConnection({ iceServers });
        peers[userId] = pc;

        if (localStream) {
            localStream.getTracks().forEach(track => pc.addTrack(track, localStream));
        }
        if (screenStream) {
            screenStream.getTracks().forEach(track => pc.addTrack(track, screenStream));
        }

        pc.onicecandidate = async (event) => {
            if (event.candidate && voiceHubConnection?.state === signalR.HubConnectionState.Connected) {
                await voiceHubConnection.invoke(
                    'SendIceCandidate', userId, roomId, JSON.stringify(event.candidate)
                );
            }
        };

        pc.ontrack = (event) => {
            const stream = event.streams[0];
            if (!stream) return;

            if (event.track.kind === 'audio') {
                attachRemoteAudioElement(userId, stream);
            } else if (event.track.kind === 'video') {
                if (remoteScreenStreamIds[userId] && stream.id === remoteScreenStreamIds[userId]) {
                    remoteScreenStreams[userId] = stream;
                } else {
                    remoteCameraStreams[userId] = stream;
                }
            }
        };

        pc.oniceconnectionstatechange = () => {
            if (pc.iceConnectionState === 'failed') pc.restartIce();
        };

        return pc;
    }

    function attachRemoteAudioElement(userId, stream) {
        let container = document.getElementById('webrtc-audio-container');
        if (!container) {
            container = document.createElement('div');
            container.id = 'webrtc-audio-container';
            container.style.display = 'none';
            document.body.appendChild(container);
        }

        let audioEl = document.getElementById(`remote-audio-${userId}`);
        if (!audioEl) {
            audioEl = document.createElement('audio');
            audioEl.id = `remote-audio-${userId}`;
            audioEl.autoplay = true;
            audioEl.playsInline = true;
            container.appendChild(audioEl);
        }
        audioEl.srcObject = stream;
    }

    function removeRemoteMediaElement(userId) {
        const el = document.getElementById(`remote-audio-${userId}`);
        if (el) { el.srcObject = null; el.remove(); }
    }

    function startVoiceActivityDetection(callback) {
        if (!localStream || typeof AudioContext === 'undefined') return null;
        let audioCtx;
        try { audioCtx = new AudioContext(); } catch { return null; }

        const source = audioCtx.createMediaStreamSource(localStream);
        const analyser = audioCtx.createAnalyser();
        analyser.fftSize = 256;
        source.connect(analyser);

        const dataArray = new Uint8Array(analyser.frequencyBinCount);
        const SPEAKING_THRESHOLD = 30;
        let speaking = false;

        const checkInterval = setInterval(() => {
            if (isLocalMuted) {
                if (speaking) { speaking = false; callback(false); }
                return;
            }
            analyser.getByteFrequencyData(dataArray);
            let sum = 0;
            for (let i = 0; i < dataArray.length; i++) sum += dataArray[i];
            const avg = sum / dataArray.length;

            if (avg > SPEAKING_THRESHOLD && !speaking) { speaking = true; callback(true); }
            else if (avg <= SPEAKING_THRESHOLD && speaking) { speaking = false; callback(false); }
        }, 200);

        return () => {
            clearInterval(checkInterval);
            audioCtx.close().catch(() => {});
        };
    }

    return {
        on,
        joinRoom,
        leaveRoom,
        toggleMute,
        toggleVideo,
        startScreenShare,
        stopScreenShare,
        attachLocalCamera,
        attachRemoteCamera,
        attachWatchStream,
        detachWatchStream,
        createSubRoom
    };
})();

window.LarratWebRTC = LarratWebRTC;
