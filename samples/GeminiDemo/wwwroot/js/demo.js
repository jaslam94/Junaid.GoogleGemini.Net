// Media helpers for the demo. No key is handled here.
window.demo = {
    // Creates a blob URL from a .NET stream reference and points the element at it.
    setMedia: async function (elementId, streamReference, mimeType) {
        const buffer = await streamReference.arrayBuffer();
        const blob = new Blob([buffer], { type: mimeType });
        const url = URL.createObjectURL(blob);
        const element = document.getElementById(elementId);

        if (element) {
            element.src = url;
            element.dataset.blobUrl = url;
        }

        return url;
    },

    revokeUrl: function (url) {
        if (url) {
            URL.revokeObjectURL(url);
        }
    },

    // Starts a microphone recording. Throws when the browser denies the microphone.
    startRecording: async function () {
        const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
        let recorder;
        try {
            recorder = new MediaRecorder(stream);
        } catch (error) {
            stream.getTracks().forEach(track => track.stop());
            throw error;
        }

        window.demo.chunks = [];
        recorder.ondataavailable = function (event) {
            if (event.data.size > 0) {
                window.demo.chunks.push(event.data);
            }
        };
        recorder.start();
        window.demo.mediaRecorder = recorder;
        window.demo.mediaStream = stream;
        return true;
    },

    // Stops the recorder and every microphone track, and drops the chunks.
    cancelRecording: function () {
        const recorder = window.demo.mediaRecorder;
        if (recorder && recorder.state !== 'inactive') {
            recorder.onstop = null;
            recorder.ondataavailable = null;
            recorder.stop();
        }

        const stream = window.demo.mediaStream;
        if (stream) {
            stream.getTracks().forEach(track => track.stop());
        }

        window.demo.chunks = [];
    },

    // Scrolls the active nav pill into view when the strip is too narrow.
    scrollActiveNav: function () {
        const active = document.querySelector('.demo-nav .nav-pill.active');
        if (!active) {
            return;
        }

        const nav = active.closest('.demo-nav');
        if (!nav) {
            return;
        }

        const navRect = nav.getBoundingClientRect();
        const activeRect = active.getBoundingClientRect();
        if (activeRect.left < navRect.left || activeRect.right > navRect.right) {
            nav.scrollLeft += (activeRect.left - navRect.left) - (navRect.width - activeRect.width) / 2;
        }
    },

    // Stops the recording and returns the bytes as base64.
    stopRecording: function () {
        return new Promise(function (resolve, reject) {
            const recorder = window.demo.mediaRecorder;
            if (!recorder) {
                reject('No recording is running.');
                return;
            }

            recorder.onstop = async function () {
                try {
                    const blob = new Blob(window.demo.chunks, { type: recorder.mimeType || 'audio/webm' });
                    const buffer = await blob.arrayBuffer();
                    const bytes = new Uint8Array(buffer);
                    let binary = '';
                    for (let i = 0; i < bytes.length; i++) {
                        binary += String.fromCharCode(bytes[i]);
                    }

                    if (window.demo.mediaStream) {
                        window.demo.mediaStream.getTracks().forEach(track => track.stop());
                    }

                    resolve({ base64: btoa(binary), mime: blob.type, size: bytes.length });
                } catch (error) {
                    reject(String(error));
                }
            };

            recorder.stop();
        });
    }
};
