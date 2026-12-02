(function () {
    "use strict";

    // Fancy Lyrics client script. Loaded on every web client page (see WebClientInjector).
    //
    // When the web client shows its lyrics page (#/lyrics, also opened by the lyrics button in the
    // now-playing bar) this draws the Fancy Lyrics view on top of it: the current line glides
    // into focus with spring physics, lines further away soften, and clicking a line seeks to it.
    // Lyrics come from the server's own lyrics API; playback position and seeking go through the
    // web client's playback manager, so it also follows remote-controlled sessions.

    if (window.__fancyLyricsLoaded) {
        return;
    }
    window.__fancyLyricsLoaded = true;

    const scriptSrc = (document.currentScript && document.currentScript.src) || "";
    const version = (/[?&]v=([^&]+)/.exec(scriptSrc) || [])[1] || String(Date.now());
    const CONFIG_KEY = "fancyLyrics.config";
    const TICKS_PER_MS = 10000;

    // Spring tuning: slightly under-damped, so lines settle with a hint of bounce.
    const SPRING_STIFFNESS = 170;
    const SPRING_DAMPING = 23;
    // Each line below the active one starts moving a little later, which gives the "wave".
    const STAGGER_MS = 38;
    const MAX_STAGGER_LINES = 10;
    // Where the active line sits, as a fraction of the lyrics area's height.
    const ANCHOR = 0.36;
    // After the user scrolls by hand, auto-follow resumes after this long without input.
    const MANUAL_SCROLL_MS = 2800;
    // Instrumental breaks at least this long show the interlude dots.
    const INTERLUDE_MIN_MS = 3500;
    // With word timing, silence this long after a line's last word also counts as a break.
    const TRAILING_SILENCE_MS = 4500;
    // The dots swell and fade out over the last part of a break.
    const DOTS_EXIT_MS = 500;
    // Word timing without an end: assume this long.
    const DEFAULT_WORD_MS = 450;
    // Words held at least this long get the letter-by-letter wave.
    const HELD_WORD_MS = 900;

    const reduceMotion = window.matchMedia ? window.matchMedia("(prefers-reduced-motion: reduce)") : { matches: false };

    // ---------- settings ----------

    let config = readCachedConfig();
    let configFetched = false;

    function readCachedConfig() {
        try {
            const cached = JSON.parse(window.localStorage.getItem(CONFIG_KEY) || "null");
            if (cached && typeof cached === "object") {
                return cached;
            }
        } catch (_) {
            // Ignore: storage unavailable or invalid.
        }
        return { enabled: true, dynamicBackground: true, wordSync: true, estimateWords: true, interludeDots: true, vocalLayout: true, lrcLib: true, romanization: true };
    }

    function pick(obj, name) {
        const upper = name.charAt(0).toUpperCase() + name.slice(1);
        return obj[name] !== undefined ? obj[name] : obj[upper];
    }

    function refreshConfig() {
        const api = window.ApiClient;
        if (configFetched || !api || !isSignedIn()) {
            return;
        }
        configFetched = true;
        api.getJSON(api.getUrl("FancyLyrics/ClientConfig")).then(function (result) {
            config = {
                enabled: pick(result, "enabled") !== false,
                dynamicBackground: pick(result, "dynamicBackground") !== false,
                wordSync: pick(result, "wordSync") !== false,
                interludeDots: pick(result, "interludeDots") !== false,
                vocalLayout: pick(result, "vocalLayout") !== false,
                lrcLib: pick(result, "lrcLib") !== false,
                estimateWords: pick(result, "estimateWords") !== false,
                romanization: pick(result, "romanization") !== false
            };
            try {
                window.localStorage.setItem(CONFIG_KEY, JSON.stringify(config));
            } catch (_) {
                // Ignore.
            }
            update();
        }, function () {
            configFetched = false;
        });
    }

    function isSignedIn() {
        const api = window.ApiClient;
        try {
            return Boolean(api && api.getCurrentUserId && api.getCurrentUserId() && api.accessToken && api.accessToken());
        } catch (_) {
            return false;
        }
    }

    // ---------- playback manager ----------
    //
    // The web client doesn't expose its playback manager globally. It is found once through the
    // webpack module registry: the module whose source defines getCurrentPlayer, already loaded by
    // the app shell, exports the singleton instance.

    let playbackManagerCache = null;
    let playbackManagerSearched = false;

    function isPlaybackManager(value) {
        return Boolean(value) && typeof value === "object"
            && typeof value.getCurrentPlayer === "function"
            && typeof value.currentTime === "function"
            && typeof value.currentItem === "function"
            && typeof value.seek === "function";
    }

    function playbackManager() {
        if (playbackManagerCache || playbackManagerSearched) {
            return playbackManagerCache;
        }
        playbackManagerSearched = true;

        const registry = window.webpackChunk;
        if (!registry || typeof registry.push !== "function") {
            console.warn("[Fancy Lyrics] Web client module registry not found; using the built-in lyrics page.");
            return null;
        }

        try {
            let require = null;
            registry.push([[Symbol("fancy-lyrics")], {}, function (r) { require = r; }]);
            const factories = (require && require.m) || {};
            for (const id of Object.keys(factories)) {
                const source = Function.prototype.toString.call(factories[id]);
                if (source.indexOf("\"getCurrentPlayer\"") < 0 && source.indexOf("getCurrentPlayer()") < 0) {
                    continue;
                }
                const exports = require(id);
                for (const key of Object.keys(exports || {})) {
                    if (isPlaybackManager(exports[key])) {
                        playbackManagerCache = exports[key];
                        return playbackManagerCache;
                    }
                }
            }
        } catch (error) {
            console.warn("[Fancy Lyrics] Could not reach the playback manager.", error);
        }

        console.warn("[Fancy Lyrics] Playback manager not found; using the built-in lyrics page.");
        return null;
    }

    // ---------- routing ----------

    function isLyricsRoute() {
        return /^#\/lyrics(?:[/?]|$)/i.test(window.location.hash || "");
    }

    function watchRoute() {
        ["pushState", "replaceState"].forEach(function (name) {
            const original = history[name];
            history[name] = function () {
                const result = original.apply(this, arguments);
                window.setTimeout(update, 0);
                return result;
            };
        });
        window.addEventListener("popstate", update);
        window.addEventListener("hashchange", update);
        // Safety net for navigation that bypasses the hooks above.
        window.setInterval(update, 1000);
    }

    function update() {
        if (!isLyricsRoute()) {
            closeView();
            return;
        }
        refreshConfig();
        if (!config.enabled || !isSignedIn()) {
            closeView();
            return;
        }
        const pm = playbackManager();
        if (pm) {
            openView(pm);
        }
    }

    // ---------- view ----------

    let view = null;

    function el(tag, className, parent) {
        const node = document.createElement(tag);
        if (className) {
            node.className = className;
        }
        if (parent) {
            parent.appendChild(node);
        }
        return node;
    }

    function loadStyles() {
        if (document.querySelector("link[data-fancy-lyrics-css]")) {
            return;
        }
        const link = document.createElement("link");
        link.rel = "stylesheet";
        link.setAttribute("data-fancy-lyrics-css", "");
        link.href = new URL("fancy-lyrics.css?v=" + version, scriptSrc || window.location.href).href;
        document.head.appendChild(link);
    }

    function openView(pm) {
        if (view) {
            return;
        }
        loadStyles();
        view = createView(pm);
        document.body.appendChild(view.root);
        document.documentElement.classList.add("fancyLyricsOpen");
        // Next frame, so the entrance transition runs.
        requestAnimationFrame(function () {
            if (view) {
                view.root.classList.add("fl-visible");
            }
        });
        view.start();
    }

    function closeView() {
        if (!view) {
            return;
        }
        const closing = view;
        view = null;
        closing.stop();
        document.documentElement.classList.remove("fancyLyricsOpen");
        // Closing is quicker than opening and eases in, so it gets out of the way.
        closing.root.classList.add("fl-closing");
        closing.root.classList.remove("fl-visible");
        window.setTimeout(function () {
            closing.root.remove();
        }, 400);
    }

    function leave() {
        if (window.history.length > 1) {
            window.history.back();
        } else {
            window.location.hash = "#/home";
        }
    }

    function createView(pm) {
        const root = el("div", "fancyLyrics");
        root.setAttribute("role", "region");
        root.setAttribute("aria-label", "Lyrics");

        const backdrop = el("div", "fl-backdrop", root);
        const backdropShade = el("div", "fl-backdrop-shade", backdrop);
        let backdropUrl = null;

        const close = el("button", "fl-close", root);
        close.type = "button";
        close.title = "Close lyrics";
        close.setAttribute("aria-label", "Close lyrics");
        close.innerHTML = "<span class=\"material-icons\" aria-hidden=\"true\">keyboard_arrow_down</span>";
        close.addEventListener("click", leave);

        const layout = el("div", "fl-layout", root);
        const meta = el("div", "fl-meta", layout);
        const cover = el("div", "fl-cover", meta);
        const metaText = el("div", "fl-meta-text", meta);
        const title = el("div", "fl-title", metaText);
        const artist = el("div", "fl-artist", metaText);
        const album = el("div", "fl-album", metaText);
        const sourceNote = el("div", "fl-source", metaText);
        sourceNote.hidden = true;

        // ---- toolbar (top right): lyrics timing, romanization, fullscreen
        const toolbar = el("div", "fl-toolbar", root);

        // Lyrics timing (offset), saved per song on the server. Only shown for timed lyrics.
        const timingButton = el("button", "fl-tool fl-timing-button", toolbar);
        timingButton.type = "button";
        timingButton.hidden = true;
        timingButton.title = "Lyrics timing";
        timingButton.setAttribute("aria-label", "Lyrics timing");
        timingButton.setAttribute("aria-haspopup", "dialog");
        timingButton.innerHTML = "<span class=\"material-icons\" aria-hidden=\"true\">av_timer</span><span class=\"fl-timing-badge\"></span>";
        const timingBadge = timingButton.querySelector(".fl-timing-badge");

        // Romanization on/off, remembered per browser. Only shown for songs that have it.
        const romanButton = el("button", "fl-tool fl-roman-button", toolbar);
        romanButton.type = "button";
        romanButton.hidden = true;
        romanButton.setAttribute("aria-label", "Romanization");
        romanButton.innerHTML = "<span class=\"fl-roman-glyph\" aria-hidden=\"true\">あ/A</span>";
        romanButton.addEventListener("click", function () {
            toggleRomanization();
        });

        // Fullscreen ("cinema") mode: the view itself goes fullscreen, so it brings its own
        // playback controls (the web client's now-playing bar is outside it).
        const canFullscreen = Boolean(document.fullscreenEnabled && root.requestFullscreen);
        const fullscreenButton = el("button", "fl-tool fl-fullscreen-button", toolbar);
        fullscreenButton.type = "button";
        fullscreenButton.hidden = !canFullscreen;
        fullscreenButton.addEventListener("click", toggleFullscreen);

        // ---- timing panel: move the lyrics earlier or later against the music, like the
        // subtitle offset for videos. Positive = lyrics later.
        const timingPanel = el("div", "fl-timing-panel", root);
        timingPanel.setAttribute("role", "dialog");
        timingPanel.setAttribute("aria-label", "Lyrics timing");
        timingPanel.hidden = true;
        timingPanel.innerHTML =
            "<div class=\"fl-timing-head\"><span>Lyrics timing</span><span class=\"fl-timing-saved\" aria-live=\"polite\"></span></div>" +
            "<div class=\"fl-timing-value\"><span class=\"fl-timing-number\">0.00 s</span><span class=\"fl-timing-hint\">In sync with the file</span></div>" +
            "<input class=\"fl-timing-slider\" type=\"range\" min=\"-5\" max=\"5\" step=\"0.05\" value=\"0\" aria-label=\"Lyrics offset in seconds\">" +
            "<div class=\"fl-timing-steps\">" +
            "<button type=\"button\" data-step=\"-0.5\">−0.5</button><button type=\"button\" data-step=\"-0.1\">−0.1</button>" +
            "<button type=\"button\" data-step=\"0\" class=\"fl-timing-reset\">Reset</button>" +
            "<button type=\"button\" data-step=\"0.1\">+0.1</button><button type=\"button\" data-step=\"0.5\">+0.5</button>" +
            "</div>" +
            "<div class=\"fl-timing-foot\">Lyrics early? Go <b>+</b>. Late? Go <b>−</b>. Keys: <kbd>[</kbd> <kbd>]</kbd>. Saved for this song.</div>";
        const timingNumber = timingPanel.querySelector(".fl-timing-number");
        const timingHint = timingPanel.querySelector(".fl-timing-hint");
        const timingSlider = timingPanel.querySelector(".fl-timing-slider");
        const timingSaved = timingPanel.querySelector(".fl-timing-saved");

        const controls = el("div", "fl-controls", meta);
        const progress = el("div", "fl-progress", controls);
        progress.setAttribute("role", "slider");
        progress.setAttribute("aria-label", "Seek");
        progress.tabIndex = 0;
        const progressFill = el("div", "fl-progress-fill", progress);
        const times = el("div", "fl-times", controls);
        const timeNow = el("span", "", times);
        const timeLeft = el("span", "", times);
        const buttons = el("div", "fl-buttons", controls);
        const prevButton = controlButton("skip_previous", "Previous track", function () { pm.previousTrack(); });
        const playButton = controlButton("pause", "Pause", function () { pm.playPause(); });
        const nextButton = controlButton("skip_next", "Next track", function () { pm.nextTrack(); });
        [prevButton, playButton, nextButton].forEach(function (button) {
            buttons.appendChild(button);
        });

        function controlButton(icon, label, action) {
            const button = document.createElement("button");
            button.type = "button";
            button.className = "fl-control";
            button.title = label;
            button.setAttribute("aria-label", label);
            button.innerHTML = "<span class=\"material-icons\" aria-hidden=\"true\">" + icon + "</span>";
            button.addEventListener("click", function () {
                try {
                    action();
                } catch (error) {
                    console.warn("[Fancy Lyrics] Playback control failed.", error);
                }
            });
            return button;
        }

        function durationMs() {
            try {
                const ticks = pm.duration();
                return typeof ticks === "number" && ticks > 0 ? ticks / TICKS_PER_MS : 0;
            } catch (_) {
                return 0;
            }
        }

        function seekFromPointer(event) {
            const rect = progress.getBoundingClientRect();
            const duration = durationMs();
            if (duration && rect.width) {
                seekTo(duration * Math.min(1, Math.max(0, (event.clientX - rect.left) / rect.width)));
            }
        }

        progress.addEventListener("click", seekFromPointer);
        progress.addEventListener("keydown", function (event) {
            const step = event.key === "ArrowRight" ? 5000 : event.key === "ArrowLeft" ? -5000 : 0;
            if (step) {
                event.preventDefault();
                event.stopPropagation();
                seekTo(Math.max(0, positionMs(performance.now()) + step));
            }
        });

        function formatTime(ms) {
            const total = Math.max(0, Math.floor(ms / 1000));
            const minutes = Math.floor(total / 60);
            const seconds = total % 60;
            return minutes + ":" + (seconds < 10 ? "0" : "") + seconds;
        }

        let controlsPaused = null;
        function updateControls(now) {
            const ms = positionMs(now);
            const duration = durationMs();
            progressFill.style.transform = "scaleX(" + (duration ? Math.min(1, ms / duration) : 0).toFixed(4) + ")";
            timeNow.textContent = formatTime(ms);
            timeLeft.textContent = duration ? "-" + formatTime(duration - ms) : "";
            let paused = false;
            try {
                paused = Boolean(pm.paused());
            } catch (_) {
                // Ignore.
            }
            if (paused !== controlsPaused) {
                controlsPaused = paused;
                playButton.querySelector(".material-icons").textContent = paused ? "play_arrow" : "pause";
                playButton.title = paused ? "Play" : "Pause";
                playButton.setAttribute("aria-label", playButton.title);
            }
        }

        function isFullscreen() {
            return document.fullscreenElement === root;
        }

        function toggleFullscreen() {
            if (!canFullscreen) {
                return;
            }
            if (isFullscreen()) {
                document.exitFullscreen().catch(function () {});
            } else {
                root.requestFullscreen().catch(function (error) {
                    console.warn("[Fancy Lyrics] Fullscreen was refused.", error);
                });
            }
        }

        function onFullscreenChange() {
            const active = isFullscreen();
            root.classList.toggle("fl-fullscreen", active);
            const label = active ? "Exit fullscreen" : "Fullscreen";
            fullscreenButton.title = label + " (F)";
            fullscreenButton.setAttribute("aria-label", label);
            fullscreenButton.innerHTML = "<span class=\"material-icons\" aria-hidden=\"true\">" + (active ? "fullscreen_exit" : "fullscreen") + "</span>";
            wake();
            onResize();
        }

        // In fullscreen, the buttons, controls and cursor hide after a few seconds without input.
        let idleTimer = 0;
        function wake() {
            root.classList.remove("fl-idle");
            window.clearTimeout(idleTimer);
            if (isFullscreen()) {
                idleTimer = window.setTimeout(function () {
                    root.classList.add("fl-idle");
                }, 3000);
            }
        }
        root.addEventListener("pointermove", wake);
        root.addEventListener("pointerdown", wake);

        const scroller = el("div", "fl-scroller", layout);
        const linesBox = el("div", "fl-lines", scroller);
        const status = el("div", "fl-status", scroller);

        // State
        let frame = 0;
        let running = false;
        let itemId = null;
        let itemCheckAt = 0;
        let loadToken = 0;
        // Lines and interludes, in time order:
        // { kind: "line"|"gap", start, end (ms), el, words: [{ el, start, end }], dots, y, v, target, pendingTarget, pendingAt }
        let lines = [];
        let synced = false;
        let activeIndex = -2;
        let followOffset = 0;  // translate that puts the active line at the anchor
        let manualOffset = 0;  // extra offset from manual scrolling
        let manualUntil = 0;
        let lastFrameAt = 0;
        let lastRaw = null;
        let lastRawAt = 0;
        let footerCheckAt = 0;

        function setStatus(text) {
            status.textContent = text || "";
            status.hidden = !text;
        }

        // ---- playback position
        //
        // The playback manager's time only updates ~4 times a second (measured: a median of
        // 137 ms, up to ~300 ms, behind the audio). For a local player, the media element's own
        // clock is exact every frame, so it's used, plus the offset the playback manager adds
        // for transcoded streams that started mid-song (learned whenever its time updates).
        // Remote sessions (controlling another device) fall back to the playback manager's time,
        // smoothed between its updates.
        let streamOffset = null;

        function localPlayerTime() {
            try {
                const player = pm.getCurrentPlayer();
                if (!player || !player.isLocalPlayer) {
                    return null;
                }
                // The web client's HTML players keep their <audio>/<video> element here; its clock is
                // live. (player.currentTime() returns a copy cached at the last "timeupdate".)
                const media = player._mediaElement;
                if (media instanceof HTMLMediaElement && isFinite(media.currentTime)) {
                    return media.currentTime * 1000;
                }
                if (typeof player.currentTime === "function") {
                    const t = player.currentTime();
                    return typeof t === "number" && isFinite(t) ? t : null;
                }
            } catch (_) {
                // Ignore.
            }
            return null;
        }

        function positionMs(now) {
            let raw;
            try {
                raw = pm.currentTime();
            } catch (_) {
                raw = 0;
            }
            raw = typeof raw === "number" && isFinite(raw) ? raw : 0;
            const local = localPlayerTime();
            if (raw !== lastRaw) {
                lastRaw = raw;
                lastRawAt = now;
                if (local !== null) {
                    // Smoothed, so one late sample can't make the lyrics jump.
                    const offset = raw - local;
                    streamOffset = streamOffset === null || Math.abs(offset - streamOffset) > 1500
                        ? offset
                        : streamOffset + (offset - streamOffset) * 0.2;
                    // Direct play has no offset; don't let sampling jitter invent one.
                    if (Math.abs(streamOffset) < 120) {
                        streamOffset = 0;
                    }
                }
            }
            if (local !== null && streamOffset !== null) {
                return local + streamOffset;
            }
            let paused = false;
            try {
                paused = pm.paused();
            } catch (_) {
                // Ignore.
            }
            return paused ? raw : raw + Math.min(now - lastRawAt, 1200);
        }

        function seekTo(ms) {
            try {
                pm.seek(Math.max(0, Math.round(ms * TICKS_PER_MS)));
            } catch (error) {
                console.warn("[Fancy Lyrics] Seek failed.", error);
            }
            manualOffset = 0;
            manualUntil = 0;
            // Show the new position straight away instead of waiting for the next report.
            lastRaw = ms;
            lastRawAt = performance.now();
        }

        // Seeks to a lyric time (where the line is shown, with the timing offset applied).
        function seekToLyric(ms) {
            seekTo(ms + lyricOffset);
        }

        // ---- lyrics timing (offset), saved per song
        let lyricOffset = 0;     // ms; positive = lyrics later
        let offsetSaveTimer = 0;
        let offsetToken = 0;

        function formatOffset(ms) {
            const s = ms / 1000;
            return (s > 0 ? "+" : s < 0 ? "−" : "") + Math.abs(s).toFixed(2) + " s";
        }

        function showOffset() {
            timingNumber.textContent = formatOffset(lyricOffset);
            timingHint.textContent = lyricOffset === 0
                ? "In sync with the file"
                : lyricOffset > 0 ? "Lyrics shown later" : "Lyrics shown earlier";
            timingSlider.value = String(lyricOffset / 1000);
            timingBadge.textContent = lyricOffset === 0 ? "" : (lyricOffset > 0 ? "+" : "−") + Math.abs(lyricOffset / 1000).toFixed(1);
            timingButton.classList.toggle("fl-has-offset", lyricOffset !== 0);
            timingPanel.classList.toggle("fl-offset-zero", lyricOffset === 0);
        }

        function setOffset(ms, save) {
            const clamped = Math.max(-10000, Math.min(10000, Math.round(ms / 10) * 10));
            if (clamped === lyricOffset) {
                return;
            }
            lyricOffset = clamped;
            showOffset();
            // The next frame finds the newly active line and the springs glide there.
            timingNumber.classList.remove("fl-bump");
            void timingNumber.offsetWidth;
            timingNumber.classList.add("fl-bump");
            if (save && itemId) {
                // Debounced; the song is captured now, so a save can't land on the next song.
                window.clearTimeout(offsetSaveTimer);
                timingSaved.textContent = "";
                pendingSave = { id: itemId, value: lyricOffset };
                offsetSaveTimer = window.setTimeout(flushOffsetSave, 600);
            }
        }

        // Saves a pending change now (also called when the song changes or the view closes).
        let pendingSave = null;
        function flushOffsetSave() {
            window.clearTimeout(offsetSaveTimer);
            if (pendingSave) {
                const save = pendingSave;
                pendingSave = null;
                saveOffset(save.id, save.value);
            }
        }

        function offsetUrl(id) {
            return window.ApiClient.getUrl("FancyLyrics/Offsets/" + id);
        }

        function authHeaders() {
            return {
                "Content-Type": "application/json",
                "Accept": "application/json",
                "Authorization": "MediaBrowser Token=\"" + window.ApiClient.accessToken() + "\""
            };
        }

        function saveOffset(id, value) {
            fetch(offsetUrl(id), { method: "PUT", headers: authHeaders(), body: JSON.stringify({ OffsetMs: value }) })
                .then(function (response) {
                    if (id === itemId) {
                        timingSaved.textContent = response.ok ? "Saved" : response.status === 403 ? "Only admins can save" : "Not saved";
                        timingSaved.classList.toggle("fl-error", !response.ok);
                        timingSaved.classList.remove("fl-flash");
                        void timingSaved.offsetWidth;
                        timingSaved.classList.add("fl-flash");
                    }
                }, function () {
                    if (id === itemId) {
                        timingSaved.textContent = "Not saved";
                        timingSaved.classList.add("fl-error");
                    }
                });
        }

        function loadOffset(id) {
            const token = ++offsetToken;
            lyricOffset = 0;
            showOffset();
            fetch(offsetUrl(id), { headers: authHeaders() })
                .then(function (response) { return response.ok ? response.json() : null; })
                .then(function (result) {
                    if (token === offsetToken && result) {
                        lyricOffset = Number(pick(result, "offsetMs")) || 0;
                        showOffset();
                    }
                })
                .catch(function () { /* keep 0 */ });
        }

        function openTimingPanel(open) {
            const show = open === undefined ? timingPanel.hidden : open;
            if (show) {
                timingPanel.hidden = false;
                timingSaved.textContent = "";
                requestAnimationFrame(function () {
                    timingPanel.classList.add("fl-open");
                });
            } else {
                timingPanel.classList.remove("fl-open");
                window.setTimeout(function () {
                    if (!timingPanel.classList.contains("fl-open")) {
                        timingPanel.hidden = true;
                    }
                }, 260);
            }
            timingButton.classList.toggle("fl-on", show);
            timingButton.setAttribute("aria-expanded", String(show));
        }

        timingButton.addEventListener("click", function (event) {
            event.stopPropagation();
            openTimingPanel();
        });
        timingPanel.addEventListener("click", function (event) {
            event.stopPropagation();
            const button = event.target.closest("button[data-step]");
            if (button) {
                const step = Number(button.getAttribute("data-step"));
                setOffset(step === 0 ? 0 : lyricOffset + step * 1000, true);
            }
        });
        timingSlider.addEventListener("input", function () {
            setOffset(Number(timingSlider.value) * 1000, true);
        });
        root.addEventListener("click", function () {
            if (!timingPanel.hidden) {
                openTimingPanel(false);
            }
        });

        // ---- now playing item

        function currentItem() {
            try {
                return pm.currentItem(pm.getCurrentPlayer()) || null;
            } catch (_) {
                return null;
            }
        }

        function imageUrl(item) {
            const api = window.ApiClient;
            if (!api) {
                return "";
            }
            if (item.AlbumId && item.AlbumPrimaryImageTag) {
                return api.getScaledImageUrl(item.AlbumId, { type: "Primary", tag: item.AlbumPrimaryImageTag, maxWidth: 800 });
            }
            if (item.ImageTags && item.ImageTags.Primary) {
                return api.getScaledImageUrl(item.Id, { type: "Primary", tag: item.ImageTags.Primary, maxWidth: 800 });
            }
            return "";
        }

        function showItem(item) {
            title.textContent = item ? item.Name || "" : "";
            artist.textContent = item ? (item.Artists && item.Artists.length ? item.Artists.join(", ") : item.AlbumArtist || "") : "";
            album.textContent = item ? item.Album || "" : "";
            const url = item ? imageUrl(item) : "";
            const changed = cover.getAttribute("data-url") !== url;
            cover.setAttribute("data-url", url);
            cover.style.backgroundImage = url ? "url(\"" + url + "\")" : "";
            cover.classList.toggle("fl-cover-empty", !url);
            // New song: the cover settles in with a soft spring, the text rises in after it.
            restartAnimation(metaText, "fl-meta-in");
            if (changed) {
                restartAnimation(cover, "fl-cover-in");
            }
            setBackdrop(url);
        }

        function restartAnimation(node, className) {
            node.classList.remove(className);
            void node.offsetWidth;
            node.classList.add(className);
        }

        // The backdrop is the cover art, blurred far beyond recognition. With the dynamic
        // background on, three copies of it rotate slowly at different speeds, so its colours
        // drift and mix (the same idea as Apple Music and Spicy Lyrics). A new song's art
        // cross-fades in over the old one.
        function setBackdrop(url) {
            if (url === backdropUrl) {
                return;
            }
            backdropUrl = url;
            const dynamic = config.dynamicBackground && !reduceMotion.matches;
            backdrop.classList.toggle("fl-dynamic", dynamic);

            const group = el("div", "fl-bg-group" + (url ? "" : " fl-bg-fallback"));
            if (url) {
                const count = dynamic ? 3 : 1;
                for (let i = 0; i < count; i++) {
                    const layer = el("div", "fl-bg-layer fl-bg-layer" + (i + 1), group);
                    layer.style.backgroundImage = "url(\"" + url + "\")";
                }
            }
            const previous = Array.prototype.slice.call(backdrop.querySelectorAll(".fl-bg-group"));
            backdrop.insertBefore(group, backdropShade);

            const reveal = function () {
                group.classList.add("fl-bg-shown");
                window.setTimeout(function () {
                    previous.forEach(function (node) {
                        node.remove();
                    });
                }, 1200);
            };
            if (!url) {
                requestAnimationFrame(reveal);
                return;
            }
            // Fade in once the image has loaded, so there's never a flash of nothing.
            const image = new Image();
            image.onload = image.onerror = function () {
                requestAnimationFrame(reveal);
            };
            image.src = url;
        }

        function checkItem(now) {
            if (now < itemCheckAt) {
                return;
            }
            itemCheckAt = now + 400;
            const item = currentItem();
            const id = item ? item.Id : null;
            if (id === itemId) {
                return;
            }
            flushOffsetSave();
            itemId = id;
            showItem(item);
            openTimingPanel(false);
            if (!item) {
                renderLines([], false);
                setStatus("Nothing is playing");
                return;
            }
            loadOffset(item.Id);
            loadLyrics(item);
        }

        function loadLyrics(item) {
            const token = ++loadToken;
            // The old song's lyrics drift up and fade while the new ones load.
            if (lines.length && !reduceMotion.matches) {
                linesBox.classList.add("fl-leaving");
            } else {
                renderLines([], false);
            }
            // Only say "Loading" if it actually takes a moment (no flash for fast loads).
            setStatus("");
            window.setTimeout(function () {
                if (token === loadToken && !lines.length) {
                    setStatus("Loading lyrics…");
                }
            }, 450);
            setSource(null);
            const api = window.ApiClient;
            api.getJSON(api.getUrl("Audio/" + item.Id + "/Lyrics")).then(function (result) {
                if (token === loadToken) {
                    showLyrics(result);
                }
            }, function () {
                if (token !== loadToken) {
                    return;
                }
                if (!config.lrcLib) {
                    showLyrics(null);
                    return;
                }
                // Not in the library: ask LRCLIB through the plugin.
                setStatus("Looking for lyrics on LRCLIB…");
                api.getJSON(api.getUrl("FancyLyrics/Lyrics/" + item.Id)).then(function (fetched) {
                    if (token !== loadToken) {
                        return;
                    }
                    const source = fetched && pick(fetched, "source");
                    if (fetched && pick(fetched, "instrumental")) {
                        renderLines([], false);
                        setStatus("Instrumental");
                        setSource("lrclib");
                        return;
                    }
                    showLyrics(fetched && pick(fetched, "lyrics"));
                    if (fetched && pick(fetched, "lyrics")) {
                        setSource(source);
                    }
                }, function () {
                    if (token === loadToken) {
                        showLyrics(null);
                    }
                });
            });
        }

        function showLyrics(result) {
            const entries = (result && pick(result, "lyrics")) || [];
            const metadata = (result && pick(result, "metadata")) || {};
            const isSynced = pick(metadata, "isSynced") !== false
                && entries.some(function (line) { return pick(line, "start") != null; });
            renderLines(entries, isSynced);
            setStatus(entries.length ? "" : "No lyrics for this song");
            requestRomanization();
        }

        // ---- romanization: a smaller row under each line, in Latin letters
        //
        // Every row is sent to the server, one segment per timed word (or the whole row), and
        // the romanized words get the same timing as the originals, so they fill in step.

        const NON_LATIN = /[^\u0000-ɏḀ-ỿ\s\p{P}\p{S}\p{N}]/u;
        const ROMAN_KEY = "fancyLyrics.romanize";

        function romanizationWanted() {
            try {
                return window.localStorage.getItem(ROMAN_KEY) !== "0";
            } catch (_) {
                return true;
            }
        }

        function setRomanizationShown(shown) {
            root.classList.toggle("fl-show-roman", shown);
            romanButton.classList.toggle("fl-on", shown);
            romanButton.setAttribute("aria-pressed", String(shown));
            romanButton.title = shown ? "Hide romanization (R)" : "Show romanization (R)";
            // Rows grow or shrink (animated), so the active line is re-anchored as they do.
            onResize();
            window.setTimeout(onResize, 220);
            window.setTimeout(onResize, 480);
        }

        function toggleRomanization() {
            if (romanButton.hidden) {
                return;
            }
            const shown = !root.classList.contains("fl-show-roman");
            try {
                window.localStorage.setItem(ROMAN_KEY, shown ? "1" : "0");
            } catch (_) {
                // Ignore.
            }
            setRomanizationShown(shown);
        }

        function requestRomanization() {
            romanButton.hidden = true;
            root.classList.remove("fl-show-roman");
            const rows = [];
            lines.forEach(function (line) {
                line.rows.forEach(function (row) {
                    rows.push({ line: line, row: row });
                });
            });
            if (!config.romanization || !rows.some(function (r) { return NON_LATIN.test(r.row.text); })) {
                return;
            }

            const token = loadToken;
            const api = window.ApiClient;
            // Whole rows go to the server (readings depend on context), with where each timed word is.
            const payload = rows.map(function (r) {
                const timed = r.row.words && r.row.words.length && r.row.segments.length === r.row.words.length;
                return timed
                    ? { Text: r.row.fullText, Segments: r.row.segments }
                    : { Text: r.row.text, Segments: null };
            });
            fetch(api.getUrl("FancyLyrics/Romanization"), {
                method: "POST",
                headers: {
                    "Content-Type": "application/json",
                    "Accept": "application/json",
                    "Authorization": "MediaBrowser Token=\"" + api.accessToken() + "\""
                },
                body: JSON.stringify({ Rows: payload })
            }).then(function (response) {
                return response.ok ? response.json() : null;
            }).then(function (result) {
                const romanLines = result && pick(result, "lines");
                if (token !== loadToken || !romanLines) {
                    return;
                }
                let any = false;
                rows.forEach(function (r, i) {
                    any = addRomanRow(r.line, r.row, romanLines[i] || []) || any;
                });
                if (any) {
                    romanButton.hidden = false;
                    setRomanizationShown(romanizationWanted());
                }
            }).catch(function (error) {
                console.warn("[Fancy Lyrics] Romanization failed.", error);
            });
        }

        function addRomanRow(line, row, romanized) {
            if (!romanized.some(function (text) { return text; })) {
                return false;
            }
            if (row.words && row.words.length && romanized.length !== row.words.length) {
                // Not word-aligned (shouldn't happen): show it as one plain row.
                romanized = [romanized.filter(Boolean).join(" ")];
                row = { el: row.el, text: row.text, words: null };
            }
            // Outer element animates its height open/closed (grid 0fr → 1fr); the text lives inside.
            const romanOuter = document.createElement("span");
            romanOuter.className = "fl-roman" + (row.el.classList.contains("fl-bg-text") ? " fl-roman-bg" : "");
            romanOuter.setAttribute("dir", "ltr");
            romanOuter.setAttribute("aria-hidden", "true");
            const romanRow = el("span", "fl-roman-inner", romanOuter);

            if (row.words && row.words.length && romanized.length === row.words.length) {
                romanOuter.classList.add("fl-row-words");
                let previous = null;
                row.words.forEach(function (word, i) {
                    const roman = romanized[i];
                    if (roman === "" && previous) {
                        // This word is part of the previous romanized word (e.g. 京 of 東京 →
                        // "tōkyō"): that word fills over both words' time.
                        previous.end = Math.max(previous.end, word.end);
                        return;
                    }
                    // No space before punctuation ("arigatō, mata").
                    if (previous && !/^[,.!?;:"')\]…~]/.test(roman || "")) {
                        romanRow.appendChild(document.createTextNode(" "));
                    }
                    // null: needs no romanization (Latin, numbers), shown as it is.
                    const span = el("span", word.estimated ? "fl-word fl-word-estimated" : "fl-word", romanRow);
                    span.textContent = roman || word.el.textContent;
                    previous = { el: span, start: word.start, end: word.end, estimated: word.estimated };
                    line.words.push(previous);
                });
            } else {
                romanRow.textContent = romanized[0] || row.text;
            }

            row.el.insertAdjacentElement("afterend", romanOuter);
            row.roman = romanOuter;
            return true;
        }

        // LRCLIB asks nothing in return, but credit where it's due.
        function setSource(source) {
            sourceNote.hidden = source !== "lrclib";
            sourceNote.textContent = source === "lrclib" ? "Lyrics from LRCLIB" : "";
        }

        // ---- lines

        function renderLines(entries, isSynced) {
            synced = isSynced;
            activeIndex = -2;
            manualOffset = 0;
            manualUntil = 0;
            linesBox.textContent = "";
            linesBox.classList.remove("fl-leaving");
            scroller.scrollTop = 0;
            scroller.classList.toggle("fl-plain", !isSynced);
            root.classList.toggle("fl-has-lyrics", entries.length > 0);
            timingButton.hidden = !isSynced || !entries.length;
            if (timingButton.hidden) {
                openTimingPanel(false);
            }
            // The new lines cascade in once they're built (see enterLines).
            window.requestAnimationFrame(enterLines);

            // 1. Normalise the server's lines: text, start/end in ms, word cues.
            let previousStart = 0;
            const parsed = entries.map(function (entry) {
                const text = String(pick(entry, "text") || "");
                const startTicks = pick(entry, "start");
                let start = null;
                if (isSynced) {
                    // Lines without a timestamp inherit the previous one, so they're never skipped.
                    start = typeof startTicks === "number" ? startTicks / TICKS_PER_MS : previousStart;
                    previousStart = start;
                }
                const cues = (pick(entry, "cues") || []).map(function (cue) {
                    const cueEnd = pick(cue, "end");
                    return {
                        from: pick(cue, "position") || 0,
                        to: pick(cue, "endPosition") || 0,
                        start: (pick(cue, "start") || 0) / TICKS_PER_MS,
                        end: typeof cueEnd === "number" ? cueEnd / TICKS_PER_MS : null
                    };
                }).filter(function (cue) {
                    return cue.to > cue.from;
                }).sort(function (a, b) {
                    return a.from - b.from;
                });
                return splitVocals({ text: text, start: start, cues: isSynced && config.wordSync ? cues : [] });
            });

            // Duets: the first voice keeps to the left, the second to the right, and so on.
            // Lines without a marker keep the voice of the line before.
            const voices = [];
            let currentVoice = null;
            parsed.forEach(function (entry) {
                if (entry.voice) {
                    currentVoice = entry.voice;
                    if (voices.indexOf(currentVoice) < 0) {
                        voices.push(currentVoice);
                    }
                }
                entry.side = currentVoice ? (voices.indexOf(currentVoice) % 2) + 1 : 1;
            });
            const isDuet = voices.length > 1;

            // Line-timed lyrics: estimate when each word is sung, so they fill word by word too.
            if (isSynced && config.wordSync && config.estimateWords) {
                parsed.forEach(function (entry, i) {
                    const parts = [entry.main, entry.bg].filter(function (part) {
                        return part && part.text.trim();
                    });
                    if (!parts.length || parts.some(function (part) { return part.cues.length; })) {
                        return;
                    }
                    const next = parsed[i + 1];
                    estimateCues(parts, entry.start, next ? next.start - entry.start : null);
                    entry.estimated = true;
                });
            }

            // 2. Build the list of lines and interludes.
            lines = [];
            if (isSynced && parsed.length && parsed[0].start >= INTERLUDE_MIN_MS) {
                // Instrumental intro.
                lines.push(makeGap(0, parsed[0].start));
            }
            parsed.forEach(function (entry, i) {
                const next = parsed[i + 1];
                const nextStart = next ? next.start : null;
                if (!entry.main.text.trim() && !entry.bg) {
                    // An empty line marks a break that lasts until the next line (none for the outro).
                    const isBreak = isSynced && nextStart !== null && nextStart - entry.start >= INTERLUDE_MIN_MS;
                    lines.push(isBreak ? makeGap(entry.start, nextStart) : makeSpacer(entry.start));
                    return;
                }

                const previous = lines[lines.length - 1];
                let line;
                if (!entry.main.text.trim() && previous && previous.kind === "line" && !previous.hasBg) {
                    // A line that is only backing vocals goes under the line it echoes.
                    line = previous;
                    addBackingRow(line, entry);
                } else {
                    line = makeLine(entry, isDuet ? entry.side : 1);
                    lines.push(line);
                }
                // Long silence after the last sung word, without an empty line to mark it.
                const nextIsLyric = next && (next.main.text.trim() || next.bg);
                // (Not for estimated timing: the singer may well be holding the last note.)
                if (!line.estimated && line.end !== null && nextStart !== null && nextIsLyric && nextStart - line.end >= TRAILING_SILENCE_MS
                    && !(next.bg && !next.main.text.trim())) {
                    lines.push(makeGap(line.end, nextStart));
                }
            });
        }

        // ---- estimated word timing for line-timed lyrics
        //
        // A line's words are spread over the time it's likely being sung: about a quarter second
        // per syllable, but at least 60% of the time until the next line and never past it. Each
        // word gets time in proportion to its syllables, with a little extra before a comma and on
        // the last word, which singers tend to hold. Chinese, Japanese and Korean characters count
        // one syllable each and fill one character at a time.

        const MS_PER_SYLLABLE = 240;
        const CJK = "぀-ヿ㐀-䶿一-鿿豈-﫿가-힯";
        const TOKEN = new RegExp("[" + CJK + "]|[^\\s" + CJK + "]+", "g");
        const CJK_CHAR = new RegExp("^[" + CJK + "]$");
        const LETTER = /\p{L}/u;
        const VOWELS = /[aeiouyàáâãäåæèéêëìíîïòóôõöøùúûüýÿœаеёиоуыэюяіїєαεηιουω]+/gi;

        function syllables(token) {
            if (CJK_CHAR.test(token)) {
                return 1;
            }
            if (!LETTER.test(token)) {
                return 0;
            }
            const word = token.toLowerCase();
            const groups = word.match(VOWELS);
            if (!groups) {
                // Scripts without listed vowels: roughly one syllable per three letters.
                return Math.max(1, Math.round(word.replace(/[^\p{L}]/gu, "").length / 3));
            }
            let count = groups.length;
            // Silent final "e" in English ("time", "love"), but not "-le" ("little").
            if (count > 1 && /[^aeiouyl]e$/.test(word)) {
                count--;
            }
            return Math.max(1, count);
        }

        function estimateCues(parts, start, window) {
            const units = [];
            parts.forEach(function (part) {
                const partUnits = [];
                let match;
                TOKEN.lastIndex = 0;
                while ((match = TOKEN.exec(part.text)) !== null) {
                    const count = syllables(match[0]);
                    let weight = Math.max(0.25, count);
                    if (/[,;:、，]$/.test(match[0])) {
                        weight += 0.6;
                    }
                    partUnits.push({ part: part, from: match.index, to: match.index + match[0].length, syllables: count, weight: weight });
                }
                if (partUnits.length) {
                    partUnits[partUnits.length - 1].weight += 0.5;
                }
                Array.prototype.push.apply(units, partUnits);
            });
            if (!units.length) {
                return;
            }

            const totalSyllables = units.reduce(function (sum, unit) { return sum + unit.syllables; }, 0);
            let sung = Math.max(1, totalSyllables) * MS_PER_SYLLABLE;
            if (window !== null && window > 0) {
                const latest = Math.max(window * 0.5, window - 250);
                sung = Math.min(Math.max(sung, window * 0.6), latest);
            } else {
                sung = Math.min(sung, 6000);
            }

            const totalWeight = units.reduce(function (sum, unit) { return sum + unit.weight; }, 0);
            let t = start;
            parts.forEach(function (part) {
                part.cues = [];
                part.estimated = true;
            });
            units.forEach(function (unit) {
                const duration = sung * unit.weight / totalWeight;
                unit.part.cues.push({ from: unit.from, to: unit.to, start: t, end: t + duration });
                t += duration;
            });
        }

        // Entrance: lines near the active one rise in one after another. Only the first dozen are
        // staggered; the rest are off-screen anyway.
        function enterLines() {
            if (reduceMotion.matches) {
                return;
            }
            // Around the line that's about to be active (the song may be well under way).
            const anchor = synced && lines.length ? Math.max(0, findActive(positionMs(performance.now()) - lyricOffset)) : 0;
            lines.forEach(function (line, i) {
                const distance = i - anchor + 3;
                if (distance < 0 || distance > 12) {
                    return;
                }
                line.el.style.setProperty("--fl-i", String(distance));
                line.el.classList.add("fl-enter");
                window.setTimeout(function () {
                    line.el.classList.remove("fl-enter");
                }, 900 + distance * 45);
            });
        }

        // A soft flash on the line you clicked, so the seek feels acknowledged.
        function pulse(node) {
            node.classList.remove("fl-pulse");
            void node.offsetWidth;
            node.classList.add("fl-pulse");
            window.setTimeout(function () {
                node.classList.remove("fl-pulse");
            }, 700);
        }

        // ---- duets and backing vocals in plain LRC text
        //
        // Voice markers: "v1:", "v2:" ... (the enhanced LRC convention) or "F:", "M:", "D:" at the
        // start of a line. Backing vocals: a trailing "(...)" part, or a whole line in parentheses.
        // Word cues index into the line's text, so every cut re-bases the cues onto the new text.

        function segment(text, cues, from, to) {
            return {
                text: text.slice(from, to),
                cues: cues.map(function (cue) {
                    return { from: Math.max(cue.from, from) - from, to: Math.min(cue.to, to) - from, start: cue.start, end: cue.end };
                }).filter(function (cue) {
                    return cue.to > cue.from;
                })
            };
        }

        function splitVocals(entry) {
            let text = entry.text;
            let cues = entry.cues;
            entry.voice = null;
            entry.bg = null;

            // Markers are never shown; they only steer the layout when it's enabled.
            const marker = /^\s*(v\d{1,2}|[FMD])\s*:\s*/.exec(text);
            if (marker) {
                entry.voice = config.vocalLayout ? marker[1].toLowerCase() : null;
                const cut = segment(text, cues, marker[0].length, text.length);
                text = cut.text;
                cues = cut.cues;
            }

            if (config.vocalLayout) {
                const trimmedEnd = text.replace(/\s+$/, "").length;
                const whole = /^(\s*)\(([^()]*)\)\s*$/.exec(text);
                const trailing = /\(([^()]*)\)\s*$/.exec(text);
                if (whole) {
                    const open = whole[1].length;
                    entry.bg = segment(text, cues, open + 1, open + 1 + whole[2].length);
                    entry.main = { text: "", cues: [] };
                    return entry;
                }
                if (trailing && trailing.index > 0 && text.slice(0, trailing.index).trim()) {
                    entry.bg = segment(text, cues, trailing.index + 1, trimmedEnd - 1);
                    entry.main = segment(text, cues, 0, trailing.index);
                    return entry;
                }
            }

            entry.main = { text: text, cues: cues };
            return entry;
        }

        function item(kind, className, start) {
            const node = el("div", className, linesBox);
            return {
                kind: kind, start: start, end: null, el: node, words: [], dots: null,
                hasBg: false, bgRow: null, bgStart: null, rows: [],
                y: 0, v: 0, target: 0, pendingTarget: null, pendingAt: 0
            };
        }

        function makeSpacer(start) {
            return item("spacer", "fl-line fl-spacer", start);
        }

        function makeGap(start, end) {
            if (!config.interludeDots) {
                return makeSpacer(start);
            }
            const gap = item("gap", "fl-line fl-interlude", start);
            gap.end = end;
            gap.el.setAttribute("aria-hidden", "true");
            const dots = el("div", "fl-dots", gap.el);
            gap.dots = [el("span", "", dots), el("span", "", dots), el("span", "", dots)];
            return gap;
        }

        // Fills a row with the text, one span per timed word (the text between words stays plain).
        function fillRow(row, part, line) {
            const text = part.text;
            // Remembered for romanization: which element, its text, and its words (if timed).
            const rowInfo = { el: row, text: text.trim(), fullText: text, words: null, segments: [], roman: null };
            line.rows.push(rowInfo);
            if (!part.cues.length) {
                row.textContent = text.trim();
                return;
            }
            const firstWord = line.words.length;
            row.classList.add("fl-row-words");
            let cursor = 0;
            part.cues.forEach(function (cue, i) {
                if (cue.from > cursor) {
                    row.appendChild(document.createTextNode(text.slice(cursor, cue.from)));
                }
                const wordFrom = Math.max(cue.from, cursor);
                const raw = text.slice(wordFrom, cue.to);
                const word = raw.replace(/\s+$/, "");
                if (word) {
                    rowInfo.segments.push([wordFrom, wordFrom + word.length]);
                    const span = el("span", part.estimated ? "fl-word fl-word-estimated" : "fl-word", row);
                    const following = part.cues[i + 1];
                    const end = Math.max(cue.end !== null ? cue.end : (following ? following.start : cue.start + DEFAULT_WORD_MS), cue.start + 60);
                    const entry = { el: span, start: cue.start, end: end, estimated: Boolean(part.estimated), letters: null };
                    // Held notes (real timing only) get the letter wave: each letter fills, lifts
                    // and glows in turn as the note is sung.
                    const letters = Array.from(word);
                    if (!part.estimated && end - cue.start >= HELD_WORD_MS && letters.length >= 2 && letters.length <= 14 && !/[぀-鿿가-힯]/.test(word)) {
                        span.classList.add("fl-word-letters");
                        entry.letters = letters.map(function (letter) {
                            const letterSpan = el("span", "fl-letter", span);
                            letterSpan.textContent = letter;
                            return { el: letterSpan, lastP: -1 };
                        });
                    } else {
                        span.textContent = word;
                    }
                    line.words.push(entry);
                }
                if (raw.length > word.length) {
                    row.appendChild(document.createTextNode(raw.slice(word.length)));
                }
                cursor = Math.max(cursor, cue.to);
            });
            if (cursor < text.length) {
                row.appendChild(document.createTextNode(text.slice(cursor)));
            }
            rowInfo.words = line.words.slice(firstWord);
        }

        function lineEnd(line) {
            return line.words.reduce(function (end, word) {
                return end === null || word.end > end ? word.end : end;
            }, null);
        }

        function addBackingRow(line, entry) {
            const row = el("span", "fl-bg-text", line.el);
            fillRow(row, entry.bg, line);
            line.hasBg = true;
            // Without word timing, the backing row lights up from its own start time.
            line.bgRow = row;
            line.bgStart = entry.start !== null && entry.start > line.start ? entry.start : null;
            line.end = lineEnd(line);
            line.estimated = line.estimated || Boolean(entry.estimated);
        }

        function makeLine(entry, side) {
            const line = item("line", "fl-line" + (side === 2 ? " fl-voice-2" : ""), entry.start);
            line.el.setAttribute("dir", "auto");
            line.estimated = Boolean(entry.estimated);
            if (entry.main.text.trim()) {
                fillRow(el("span", "fl-line-text", line.el), entry.main, line);
            }
            line.end = lineEnd(line);
            if (entry.bg) {
                addBackingRow(line, entry);
            }

            if (synced) {
                line.el.classList.add("fl-seekable");
                line.el.addEventListener("click", function () {
                    seekToLyric(line.start);
                    pulse(line.el);
                });
            }
            return line;
        }

        // Word fill and interlude dots for the active item, every frame.
        function updateActive(ms) {
            const line = lines[activeIndex];
            if (!line) {
                return;
            }
            if (line.bgRow) {
                line.bgRow.classList.toggle("fl-bg-waiting", line.bgStart !== null && ms < line.bgStart);
            }
            if (line.kind === "line" && line.words.length) {
                for (let i = 0; i < line.words.length; i++) {
                    const word = line.words[i];
                    const p = Math.min(1, Math.max(0, (ms - word.start) / (word.end - word.start)));
                    if (p === word.lastP) {
                        continue; // Nothing changed (not started yet, or already sung).
                    }
                    word.lastP = p;
                    // Each word rises a touch as it's sung and stays up until the line ends.
                    word.el.style.transform = p > 0 ? "translate3d(0," + (-0.045 * easeOut(p)).toFixed(4) + "em,0)" : "";
                    if (word.letters) {
                        updateLetters(word, p);
                        continue;
                    }
                    // The gradient edge runs from just before the word to just past it. Estimated
                    // words have a wider, softer edge: the timing is a guess, so it shouldn't look exact.
                    const edge = word.estimated ? 35 : 15;
                    word.el.style.setProperty("--fl-fill", (p * (100 + 2 * edge) - edge).toFixed(1) + "%");
                    // Held notes too long for the letter wave still glow while sung.
                    const held = !word.estimated && word.end - word.start >= HELD_WORD_MS;
                    word.el.classList.toggle("fl-word-glow", held && p > 0 && p < 1);
                }
            } else if (line.kind === "gap" && line.dots) {
                const duration = line.end - line.start;
                const fillTime = Math.max(1, duration - DOTS_EXIT_MS);
                const p = Math.min(1, Math.max(0, (ms - line.start) / fillTime));
                line.dots.forEach(function (dot, i) {
                    const dotP = Math.min(1, Math.max(0, p * 3 - i));
                    dot.style.opacity = (0.3 + 0.7 * dotP).toFixed(3);
                });
                line.el.classList.toggle("fl-dots-exit", line.end - ms <= DOTS_EXIT_MS);
            }
        }

        // The letter wave: letters overlap (each starts before the last one ends), and each one
        // swells, lifts and glows at the moment it's sung, then settles at the sung height.
        function updateLetters(word, p) {
            const n = word.letters.length;
            const spread = 2.2;
            for (let j = 0; j < n; j++) {
                const letter = word.letters[j];
                const lp = Math.min(1, Math.max(0, (p * (n + spread) - j) / spread));
                if (Math.abs(lp - letter.lastP) < 0.004) {
                    continue;
                }
                letter.lastP = lp;
                const wave = Math.sin(Math.PI * lp);
                letter.el.style.setProperty("--fl-fill", (lp * 130 - 15).toFixed(1) + "%");
                letter.el.style.transform = lp > 0
                    ? "translate3d(0," + (-0.07 * wave).toFixed(4) + "em,0) scale(" + (1 + 0.07 * wave).toFixed(4) + ")"
                    : "";
                letter.el.style.filter = wave > 0.02
                    ? "drop-shadow(0 0 " + (0.12 + 0.2 * wave).toFixed(3) + "em rgba(255,255,255," + (0.65 * wave).toFixed(3) + "))"
                    : "";
            }
        }

        // When a line stops being active: words sung (moving forward) keep their fill, and the
        // line's lit colour fades to the dim "sung" colour (CSS); after a jump back they empty.
        function resetItem(line, sung) {
            if (line.bgRow) {
                line.bgRow.classList.remove("fl-bg-waiting");
            }
            line.words.forEach(function (word) {
                word.lastP = undefined;
                word.el.style.setProperty("--fl-fill", sung ? "135%" : "-35%");
                word.el.style.transform = "";
                word.el.classList.remove("fl-word-glow");
                if (word.letters) {
                    word.letters.forEach(function (letter) {
                        letter.lastP = -1;
                        letter.el.style.setProperty("--fl-fill", sung ? "135%" : "-35%");
                        letter.el.style.transform = "";
                        letter.el.style.filter = "";
                    });
                }
            });
            if (line.dots) {
                line.dots.forEach(function (dot) {
                    dot.style.opacity = "";
                });
                line.el.classList.remove("fl-dots-exit");
            }
        }

        function easeOut(t) {
            return 1 - Math.pow(1 - t, 3);
        }

        function findActive(ms) {
            // Last line whose start is <= ms (binary search; lines are in time order).
            let lo = 0;
            let hi = lines.length - 1;
            let found = -1;
            while (lo <= hi) {
                const mid = (lo + hi) >> 1;
                if (lines[mid].start <= ms) {
                    found = mid;
                    lo = mid + 1;
                } else {
                    hi = mid - 1;
                }
            }
            return found;
        }

        function anchorOffset(index) {
            const line = lines[Math.max(0, index)];
            if (!line) {
                return 0;
            }
            const anchor = scroller.clientHeight * ANCHOR;
            return anchor - (line.el.offsetTop + line.el.offsetHeight / 2);
        }

        function setActive(index, now) {
            const previous = activeIndex;
            activeIndex = index;
            if (lines[previous]) {
                resetItem(lines[previous], index > previous);
            }
            // After a jump, lines that are now past are fully sung, and future ones empty.
            if (previous < -1 || Math.abs(index - previous) > 1) {
                lines.forEach(function (line, i) {
                    if (i !== index && i !== previous && line.words.length) {
                        resetItem(line, i < index);
                    }
                });
            }
            lines.forEach(function (line, i) {
                const distance = Math.abs(i - Math.max(0, index));
                line.el.classList.toggle("fl-active", i === index);
                line.el.classList.toggle("fl-past", i < index);
                line.el.setAttribute("data-distance", String(Math.min(distance, 4)));
            });

            followOffset = anchorOffset(index);
            // A big jump (seek, first render) moves everything together; normal progress staggers.
            const jump = previous < -1 || Math.abs(index - previous) > 2;
            lines.forEach(function (line, i) {
                const behind = i - Math.max(0, index);
                const delay = jump || behind <= 0 ? 0 : Math.min(behind, MAX_STAGGER_LINES) * STAGGER_MS;
                line.pendingTarget = followOffset;
                line.pendingAt = now + delay;
            });
            if (previous < -1 || reduceMotion.matches) {
                lines.forEach(function (line) {
                    line.y = line.target = followOffset;
                    line.v = 0;
                    line.pendingTarget = null;
                });
            }
        }

        function stepSprings(now, dt) {
            const manual = now < manualUntil;
            if (!manual && manualOffset !== 0) {
                // Hand-scrolling finished: glide back to the active line.
                manualOffset = 0;
                lines.forEach(function (line) {
                    line.pendingTarget = followOffset;
                    line.pendingAt = now;
                });
            }

            for (let i = 0; i < lines.length; i++) {
                const line = lines[i];
                if (manual) {
                    line.target = followOffset + manualOffset;
                    line.pendingTarget = null;
                } else if (line.pendingTarget !== null && now >= line.pendingAt) {
                    line.target = line.pendingTarget;
                    line.pendingTarget = null;
                }

                if (reduceMotion.matches) {
                    line.y = line.target;
                    line.v = 0;
                } else if (line.y !== line.target || line.v !== 0) {
                    // Two half-steps per frame: steadier on slow frames, no overshoot blow-ups.
                    for (let s = 0; s < 2; s++) {
                        const force = SPRING_STIFFNESS * (line.target - line.y) - SPRING_DAMPING * line.v;
                        line.v += force * dt / 2;
                        line.y += line.v * dt / 2;
                    }
                    if (Math.abs(line.target - line.y) < 0.05 && Math.abs(line.v) < 0.05) {
                        line.y = line.target;
                        line.v = 0;
                    }
                }
                // Only touch the DOM when the line actually moved.
                if (line.y !== line.drawnY) {
                    line.drawnY = line.y;
                    line.el.style.transform = "translate3d(0," + line.y.toFixed(2) + "px,0)";
                }
            }
        }

        // ---- manual scrolling (wheel and touch) pauses auto-follow for a moment

        function nudge(deltaY) {
            if (!synced || !lines.length) {
                return;
            }
            const first = anchorOffset(0);
            const last = anchorOffset(lines.length - 1);
            manualOffset = Math.max(last - followOffset, Math.min(first - followOffset, manualOffset - deltaY));
            manualUntil = performance.now() + MANUAL_SCROLL_MS;
        }

        scroller.addEventListener("wheel", function (event) {
            if (!synced) {
                return;
            }
            event.preventDefault();
            nudge(event.deltaMode === 1 ? event.deltaY * 32 : event.deltaY);
        }, { passive: false });

        let touchY = null;
        scroller.addEventListener("touchstart", function (event) {
            touchY = event.touches[0].clientY;
        }, { passive: true });
        scroller.addEventListener("touchmove", function (event) {
            if (touchY === null || !synced) {
                return;
            }
            const y = event.touches[0].clientY;
            nudge(touchY - y);
            touchY = y;
        }, { passive: true });
        scroller.addEventListener("touchend", function () {
            touchY = null;
        });

        function onKey(event) {
            if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey || document.querySelector(".dialogContainer .dialog")) {
                return;
            }
            const target = event.target;
            if (target && (target.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(target.tagName))) {
                return;
            }
            if (event.key === "Escape" && !timingPanel.hidden) {
                openTimingPanel(false);
            } else if (event.key === "Escape" && !isFullscreen()) {
                leave();
            } else if ((event.key === "[" || event.key === "]") && !timingButton.hidden) {
                event.preventDefault();
                setOffset(lyricOffset + (event.key === "]" ? 100 : -100), true);
            } else if (event.key === "f" || event.key === "F") {
                event.preventDefault();
                toggleFullscreen();
            } else if (event.key === "r" || event.key === "R") {
                event.preventDefault();
                toggleRomanization();
            }
        }

        function onResize() {
            if (synced && activeIndex > -2) {
                followOffset = anchorOffset(activeIndex);
                lines.forEach(function (line) {
                    line.pendingTarget = followOffset;
                    line.pendingAt = 0;
                });
            }
        }

        // ---- keep clear of the now-playing bar

        function checkFooter(now) {
            if (now < footerCheckAt) {
                return;
            }
            footerCheckAt = now + 500;
            const footer = document.querySelector(".appfooter");
            const height = footer && footer.offsetHeight && !footer.classList.contains("headroom--unpinned") ? footer.offsetHeight : 0;
            root.style.setProperty("--fl-footer", height + "px");
        }

        // ---- main loop

        function tick(now) {
            if (!running) {
                return;
            }
            const dt = Math.min(0.05, lastFrameAt ? (now - lastFrameAt) / 1000 : 0.016);
            lastFrameAt = now;

            checkFooter(now);
            checkItem(now);
            if (root.classList.contains("fl-fullscreen")) {
                updateControls(now);
            }

            if (synced && lines.length) {
                // Lyric time: the playback position with the song's timing offset applied.
                const ms = positionMs(now) - lyricOffset;
                const index = findActive(ms);
                if (index !== activeIndex) {
                    setActive(index, now);
                }
                updateActive(ms);
                stepSprings(now, dt);
            }

            frame = requestAnimationFrame(tick);
        }

        return {
            root: root,
            start: function () {
                running = true;
                document.addEventListener("keydown", onKey);
                window.addEventListener("resize", onResize);
                document.addEventListener("fullscreenchange", onFullscreenChange);
                onFullscreenChange();
                showOffset();
                frame = requestAnimationFrame(tick);
            },
            // Read-only state, for troubleshooting from the browser console: FancyLyrics.debug().
            debug: function () {
                const now = performance.now();
                return { positionMs: positionMs(now), lyricMs: positionMs(now) - lyricOffset, offsetMs: lyricOffset, streamOffsetMs: streamOffset, activeIndex: activeIndex, itemId: itemId };
            },
            stop: function () {
                running = false;
                flushOffsetSave();
                loadToken++;
                cancelAnimationFrame(frame);
                window.clearTimeout(idleTimer);
                document.removeEventListener("keydown", onKey);
                window.removeEventListener("resize", onResize);
                document.removeEventListener("fullscreenchange", onFullscreenChange);
                if (isFullscreen()) {
                    document.exitFullscreen().catch(function () {});
                }
            }
        };
    }

    window.FancyLyrics = {
        version: version,
        debug: function () {
            return view ? view.debug() : null;
        }
    };

    watchRoute();
    update();
}());
