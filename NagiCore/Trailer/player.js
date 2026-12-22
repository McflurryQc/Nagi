"use strict";

const video = document.querySelector("video");
const host = window.chrome.webview;
let stream;
let audioReported = false;

function reportTime() {
    if (!audioReported && (video.audioTracks?.length > 0 || video.webkitAudioDecodedByteCount > 0)) {
        audioReported = true;
        host.postMessage("audio");
    }
    const duration = Number.isFinite(video.duration) ? video.duration : "-";
    host.postMessage("time " + video.currentTime + " " + duration);
}

function play() {
    video.play().catch(error => {
        if (error.name !== "AbortError") host.postMessage("failed " + error.message);
    });
}

function open(url, preview) {
    video.muted = preview;
    if (preview) video.style.objectFit = "cover";
    if (new URL(url).pathname.endsWith(".m3u8") && Hls.isSupported()) {
        stream = new Hls(preview ? { capLevelToPlayerSize: true, maxBufferLength: 10, maxMaxBufferLength: 15 } : {});
        stream.on(Hls.Events.ERROR, (_event, error) => {
            if (error.fatal) host.postMessage("failed " + error.details);
        });
        stream.on(Hls.Events.MEDIA_ATTACHED, () => stream.loadSource(url));
        stream.attachMedia(video);
    } else {
        video.src = url;
    }
}

host.addEventListener("message", event => {
    const command = event.data;
    if (command.startsWith("open ")) open(command.slice(5));
    else if (command.startsWith("preview ")) open(command.slice(8), true);
    else if (command === "mute" || command === "unmute") video.muted = command === "mute";
    else if (command.startsWith("seek ")) video.currentTime = Number(command.slice(5));
    else if (command === "pause") video.pause();
    else if (command === "play") play();
});

video.addEventListener("loadeddata", () => {
    reportTime();
    host.postMessage("opened");
}, { once: true });
video.addEventListener("timeupdate", reportTime);
video.addEventListener("ended", () => host.postMessage("ended"));
video.addEventListener("error", () => host.postMessage("failed " + (video.error?.message || "video error")));
window.addEventListener("pagehide", () => stream?.destroy());
