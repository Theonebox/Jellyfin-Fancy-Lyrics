// Settings page controller for the Fancy Lyrics plugin.
//
// Jellyfin loads this file as an ES module through the page's
// data-controller="__plugin/FancyLyricsConfigurationjs" attribute and calls the
// default export once per view. It runs the animated preview, manages the Japanese
// dictionary and loads/saves the settings.

const PLUGIN_ID = "b2e65112-c37d-4629-b41e-b0aa23693933";

// Demo lyrics written for this preview. Timing is invented: each word gets a
// duration in seconds; "gap" is a pause after the line.
const DEMO = [
    { words: [["Neon ", .45], ["rivers ", .5], ["running ", .5], ["through ", .35], ["the ", .25], ["night", .9]], gap: .3 },
    { words: [["We ", .3], ["keep ", .35], ["the ", .2], ["city ", .45], ["humming ", .55], ["in ", .2], ["our ", .25], ["hands", .9]], gap: .1 },
    { kind: "bg", words: [["(humming ", .5], ["in ", .2], ["our ", .25], ["hands)", .8]], gap: .3 },
    { kind: "duet", words: [["Every ", .4], ["light ", .4], ["a ", .2], ["heartbeat, ", .7], ["every ", .4], ["street ", .4], ["a ", .2], ["song", 1.1]], gap: 0 },
    { kind: "dots", duration: 3.6 },
    { words: [["Turn ", .4], ["it ", .2], ["up ", .4], ["and ", .25], ["let ", .3], ["the ", .2], ["morning ", .6], ["wait", 1]], gap: .3 },
    { words: [["Fancy ", .5], ["lyrics ", .5], ["on ", .25], ["a ", .2], ["Jellyfin ", .6], ["stage", 1.4]], gap: 1.5 }
];

function buildTimeline() {
    let t = 0.8;
    const lines = DEMO.map(function (line) {
        const start = t;
        if (line.kind === "dots") {
            t += line.duration;
            return { kind: "dots", start: start, end: t, words: [] };
        }
        const words = line.words.map(function (w) {
            const word = { text: w[0], start: t, end: t + w[1] };
            t += w[1];
            return word;
        });
        const end = t;
        t += line.gap;
        return { kind: line.kind || "", start: start, end: end, words: words };
    });
    return { lines: lines, length: t };
}

// The preview's classes all start with "flp-": the real lyrics view's stylesheet is loaded on
// the same page once lyrics have been opened, and must not restyle the preview (or vice versa).
function startPreview(view) {
    const stage = view.querySelector("#flStage");
    const container = view.querySelector("#flLines");
    if (!stage || !container) {
        return function () {};
    }

    const reduceMotion = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const timeline = buildTimeline();
    container.innerHTML = "";
    const lineEls = timeline.lines.map(function (line, index) {
        const el = document.createElement("div");
        if (line.kind === "dots") {
            el.className = "flp-dots";
            el.innerHTML = "<span></span><span></span><span></span>";
        } else {
            el.className = "flp-line" + (line.kind ? " flp-" + line.kind : "");
            line.words.forEach(function (word) {
                const span = document.createElement("span");
                span.className = "flp-word";
                // Held words get the letter wave, like in the real view.
                if (word.end - word.start >= 0.9) {
                    span.classList.add("flp-letters");
                    word.letters = Array.from(word.text.trimEnd()).map(function (letter) {
                        const l = document.createElement("span");
                        l.className = "flp-letter";
                        l.textContent = letter;
                        span.appendChild(l);
                        return l;
                    });
                    span.appendChild(document.createTextNode(word.text.slice(word.text.trimEnd().length)));
                } else {
                    span.textContent = word.text;
                }
                word.el = span;
                el.appendChild(span);
            });
        }
        el.addEventListener("click", function () {
            seek(timeline.lines[index].start - 0.05);
        });
        container.appendChild(el);
        return el;
    });

    let origin = performance.now();
    let frame = 0;
    let lastActive = -2;

    function seek(seconds) {
        origin = performance.now() - Math.max(0, seconds) * 1000;
    }

    function activeIndex(now) {
        let index = -1;
        timeline.lines.forEach(function (line, i) {
            if (now >= line.start) {
                index = i;
            }
        });
        return index;
    }

    function scrollTo(index) {
        const target = lineEls[Math.max(0, index)];
        const offset = target.offsetTop + target.offsetHeight / 2 - stage.clientHeight * 0.42;
        container.style.transform = "translateY(" + (-offset) + "px)";
    }

    function setWord(word, p) {
        word.el.style.setProperty("--flp-fill", (p * 130 - 15).toFixed(1) + "%");
        word.el.style.transform = p > 0 ? "translateY(" + (-0.05 * (1 - Math.pow(1 - p, 3))).toFixed(4) + "em)" : "";
        if (word.letters) {
            const n = word.letters.length;
            word.letters.forEach(function (letter, j) {
                const lp = Math.min(1, Math.max(0, (p * (n + 2.2) - j) / 2.2));
                const wave = reduceMotion ? 0 : Math.sin(Math.PI * lp);
                letter.style.setProperty("--flp-fill", (lp * 130 - 15).toFixed(1) + "%");
                letter.style.transform = lp > 0 ? "translateY(" + (-0.07 * wave).toFixed(4) + "em) scale(" + (1 + 0.07 * wave).toFixed(4) + ")" : "";
                letter.style.filter = wave > 0.02 ? "drop-shadow(0 0 " + (0.12 + 0.2 * wave).toFixed(3) + "em rgba(255,255,255," + (0.65 * wave).toFixed(3) + "))" : "";
            });
        }
    }

    function tick() {
        let now = (performance.now() - origin) / 1000;
        if (now > timeline.length) {
            seek(0);
            now = 0;
            lastActive = -2;
        }

        const active = activeIndex(now);
        if (active !== lastActive) {
            lastActive = active;
            lineEls.forEach(function (el, i) {
                const distance = Math.min(3, Math.abs(i - Math.max(0, active)));
                el.classList.toggle("flp-active", i === active);
                el.classList.toggle("flp-past", i < active);
                el.setAttribute("data-distance", String(i === active ? 0 : distance));
                // Sung lines keep their fill (and fade); future ones are empty.
                (timeline.lines[i].words || []).forEach(function (word) {
                    if (i !== active) {
                        setWord(word, i < active ? 1 : 0);
                        if (word.letters) {
                            word.letters.forEach(function (letter) {
                                letter.style.transform = "";
                                letter.style.filter = "";
                            });
                        }
                        word.el.style.transform = "";
                    }
                });
            });
            scrollTo(active);
        }

        if (active >= 0) {
            const line = timeline.lines[active];
            const el = lineEls[active];
            if (line.kind === "dots") {
                const progress = (now - line.start) / (line.end - line.start);
                Array.prototype.forEach.call(el.children, function (dot, i) {
                    dot.style.opacity = (0.3 + 0.7 * Math.min(1, Math.max(0, progress * 3.4 - i))).toFixed(3);
                });
                el.classList.toggle("flp-exit", line.end - now < 0.5);
            } else {
                line.words.forEach(function (word) {
                    setWord(word, Math.min(1, Math.max(0, (now - word.start) / (word.end - word.start))));
                });
            }
        }

        frame = requestAnimationFrame(tick);
    }

    frame = requestAnimationFrame(tick);
    return function stop() {
        cancelAnimationFrame(frame);
    };
}

// Sections rise in as they scroll into view (once).
function revealSections(view) {
    const items = view.querySelectorAll(".flp-reveal");
    if (!("IntersectionObserver" in window)) {
        items.forEach(function (item) { item.classList.add("flp-in"); });
        return function () {};
    }
    const observer = new IntersectionObserver(function (entries) {
        entries.forEach(function (entry) {
            if (entry.isIntersecting) {
                entry.target.classList.add("flp-in");
                observer.unobserve(entry.target);
            }
        });
    }, { threshold: 0.12 });
    items.forEach(function (item) {
        observer.observe(item);
    });
    return function () {
        observer.disconnect();
    };
}

const FIELDS = {
    flEnable: "EnableFancyLyrics",
    flBackground: "EnableDynamicBackground",
    flWordSync: "EnableWordSync",
    flEstimate: "EnableEstimatedWordSync",
    flDots: "EnableInterludeDots",
    flVocals: "EnableVocalLayout",
    flLrcLib: "EnableLrcLib",
    flLrcLibSave: "SaveLrcLibLyrics",
    flRomanize: "EnableRomanization",
    flOffsets: "AllowUsersToSetOffsets",
    flTaskUpgrade: "LyricsTaskUpgrade",
    flTaskReplace: "LyricsTaskReplaceMusicFolderFiles"
};

// Options that only matter when another one is on are dimmed otherwise.
const DEPENDS = [
    ["flEstimateRow", "flWordSync"],
    ["flLrcLibSaveRow", "flLrcLib"],
    ["flTaskReplaceRow", "flTaskUpgrade"]
];

function updateDependencies(view) {
    DEPENDS.forEach(function (pair) {
        const row = view.querySelector("#" + pair[0]);
        const parent = view.querySelector("#" + pair[1]);
        if (row && parent) {
            row.classList.toggle("flp-disabled", !parent.checked);
        }
    });
}

function apiRequest(method, path) {
    return fetch(ApiClient.getUrl(path), {
        method: method,
        headers: { Accept: "application/json", Authorization: "MediaBrowser Token=\"" + ApiClient.accessToken() + "\"" }
    }).then(function (response) {
        if (!response.ok) {
            throw new Error("Request failed (" + response.status + ")");
        }
        return response.status === 204 ? null : response.json();
    });
}

function pick(obj, name) {
    if (!obj) {
        return undefined;
    }
    return obj[name] !== undefined ? obj[name] : obj[name.charAt(0).toUpperCase() + name.slice(1)];
}

// ---------- Japanese dictionary (download / remove, with status) ----------


function setupDictionary(view) {
    const status = view.querySelector("#flDictStatus");
    const install = view.querySelector("#flDictInstall");
    const remove = view.querySelector("#flDictRemove");
    let pollTimer = 0;

    function show(state) {
        const installed = pick(state, "installed");
        const installing = pick(state, "installing");
        const error = pick(state, "error");
        status.classList.toggle("flp-busy", Boolean(installing));
        status.classList.toggle("flp-ok", Boolean(installed));
        status.classList.toggle("flp-error", Boolean(error) && !installed);
        if (installing) {
            status.textContent = "Downloading and installing…";
        } else if (installed) {
            status.textContent = "Installed (" + Math.round(pick(state, "sizeBytes") / 1048576) + " MB). Kanji readings are on.";
        } else if (error) {
            status.textContent = "Not installed. The last attempt failed: " + error;
        } else {
            status.textContent = "Not installed. Only kana is romanized.";
        }
        install.hidden = Boolean(installed);
        install.disabled = Boolean(installing);
        remove.hidden = !installed;

        window.clearTimeout(pollTimer);
        if (installing) {
            pollTimer = window.setTimeout(refresh, 2000);
        }
    }

    function refresh() {
        return apiRequest("GET", "FancyLyrics/Romanization/Dictionary").then(show, function (error) {
            status.textContent = error.message;
        });
    }

    install.addEventListener("click", function () {
        install.disabled = true;
        status.textContent = "Downloading and installing…";
        status.classList.add("flp-busy");
        apiRequest("POST", "FancyLyrics/Romanization/Dictionary").then(function () {
            window.clearTimeout(pollTimer);
            pollTimer = window.setTimeout(refresh, 1500);
        }, function (error) {
            install.disabled = false;
            status.textContent = error.message;
        });
    });

    remove.addEventListener("click", function () {
        apiRequest("DELETE", "FancyLyrics/Romanization/Dictionary").then(show, function (error) {
            status.textContent = error.message;
        });
    });

    return {
        refresh: refresh,
        stop: function () {
            window.clearTimeout(pollTimer);
        }
    };
}

// ---------- "Download best lyrics" task (status, run, stop, last results) ----------

function setupTask(view) {
    const state = view.querySelector("#flTaskState");
    const last = view.querySelector("#flTaskLast");
    const progress = view.querySelector("#flTaskProgress");
    const stats = view.querySelector("#flTaskStats");
    const run = view.querySelector("#flTaskRun");
    const cancel = view.querySelector("#flTaskCancel");
    const forget = view.querySelector("#flTaskForget");
    let pollTimer = 0;
    let stopped = false;

    function when(iso) {
        const date = new Date(iso);
        return isNaN(date) ? "" : date.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
    }

    function stat(label, count) {
        return "<div class=\"flp-stat\"><b>" + Number(count || 0).toLocaleString() + "</b><span>" + label + "</span></div>";
    }

    function show(status) {
        const taskState = pick(status, "state");
        const running = taskState === "Running" || taskState === "Cancelling";
        const summary = pick(status, "lastRun");
        const percent = Math.round(pick(status, "progress") || 0);

        state.textContent = running ? "Running… " + percent + "%" : summary ? "Idle" : "Not run yet";
        progress.hidden = !running;
        progress.firstElementChild.style.width = percent + "%";
        run.hidden = running;
        cancel.hidden = !running;

        if (summary) {
            last.textContent = "Last run " + when(pick(summary, "finishedUtc")) + (pick(summary, "cancelled") ? " (stopped early)" : "") +
                ": " + Number(pick(summary, "songs")).toLocaleString() + " songs, " + Number(pick(summary, "checked")).toLocaleString() + " looked up on LRCLIB.";
            stats.innerHTML =
                stat("added", pick(summary, "added")) +
                stat("upgraded", pick(summary, "upgraded")) +
                stat("already best", pick(summary, "alreadyBest")) +
                stat("nothing better", pick(summary, "notFound")) +
                stat("your files kept", pick(summary, "keptFiles")) +
                stat("skipped (checked recently)", pick(summary, "skipped")) +
                (pick(summary, "failed") ? stat("failed (see log)", pick(summary, "failed")) : "");
            stats.hidden = false;
        } else {
            last.textContent = pick(status, "triggerCount") ? "" : "No schedule: it only runs when started here or in Scheduled Tasks.";
            stats.hidden = true;
        }

        window.clearTimeout(pollTimer);
        if (!stopped) {
            pollTimer = window.setTimeout(refresh, running ? 1500 : 10000);
        }
    }

    function refresh() {
        return apiRequest("GET", "FancyLyrics/LyricsTask").then(show, function (error) {
            state.textContent = error.message;
        });
    }

    run.addEventListener("click", function () {
        run.disabled = true;
        apiRequest("POST", "FancyLyrics/LyricsTask/Run").then(function () {
            run.disabled = false;
            window.setTimeout(refresh, 400);
        }, function (error) {
            run.disabled = false;
            state.textContent = error.message;
        });
    });

    cancel.addEventListener("click", function () {
        apiRequest("POST", "FancyLyrics/LyricsTask/Cancel").then(show);
    });

    forget.addEventListener("click", function (event) {
        event.preventDefault();
        apiRequest("POST", "FancyLyrics/LyricsTask/Forget").then(function (status) {
            show(status);
            Dashboard.alert("Done. The next run looks up every song on LRCLIB again.");
        });
    });

    return {
        refresh: function () {
            stopped = false;
            return refresh();
        },
        stop: function () {
            stopped = true;
            window.clearTimeout(pollTimer);
        }
    };
}

// Options that are on unless saved as off (every option except the one that's off by default).
const DEFAULT_OFF = ["flTaskReplace"];

export default function (view) {
    let stopPreview = function () {};
    let stopReveal = function () {};
    const dictionary = setupDictionary(view);
    const task = setupTask(view);

    DEPENDS.forEach(function (pair) {
        view.querySelector("#" + pair[1]).addEventListener("change", function () {
            updateDependencies(view);
        });
    });

    view.addEventListener("viewshow", function () {
        stopPreview();
        stopPreview = startPreview(view);
        stopReveal();
        stopReveal = revealSections(view);
        dictionary.refresh();
        task.refresh();

        // The installed version, from the server's plugin list.
        apiRequest("GET", "Plugins").then(function (plugins) {
            const plugin = (plugins || []).find(function (p) {
                return String(pick(p, "id")).replace(/-/g, "") === PLUGIN_ID.replace(/-/g, "");
            });
            const version = plugin && pick(plugin, "version");
            if (version) {
                // 1.0.0.0 → v1.0, 1.2.3.0 → v1.2.3
                const parts = String(version).split(".");
                while (parts.length > 2 && parts[parts.length - 1] === "0") {
                    parts.pop();
                }
                view.querySelector("#flVersion").textContent = "v" + parts.join(".");
            }
        }).catch(function () { /* keep the default */ });

        Dashboard.showLoadingMsg();
        ApiClient.getPluginConfiguration(PLUGIN_ID).then(function (config) {
            Object.keys(FIELDS).forEach(function (id) {
                const saved = config[FIELDS[id]];
                view.querySelector("#" + id).checked = saved === undefined ? DEFAULT_OFF.indexOf(id) < 0 : Boolean(saved);
            });
            view.querySelector("#flTaskRecheck").value = config.LyricsTaskRecheckDays || 30;
            updateDependencies(view);
            Dashboard.hideLoadingMsg();
        }, function () {
            Dashboard.hideLoadingMsg();
        });
    });

    view.addEventListener("viewhide", function () {
        stopPreview();
        stopPreview = function () {};
        stopReveal();
        stopReveal = function () {};
        dictionary.stop();
        task.stop();
    });

    view.querySelector("#fancyLyricsConfigForm").addEventListener("submit", function (e) {
        e.preventDefault();
        Dashboard.showLoadingMsg();
        ApiClient.getPluginConfiguration(PLUGIN_ID).then(function (config) {
            Object.keys(FIELDS).forEach(function (id) {
                config[FIELDS[id]] = view.querySelector("#" + id).checked;
            });
            const days = parseInt(view.querySelector("#flTaskRecheck").value, 10);
            config.LyricsTaskRecheckDays = Math.min(365, Math.max(1, isNaN(days) ? 30 : days));
            return ApiClient.updatePluginConfiguration(PLUGIN_ID, config);
        }).then(function (result) {
            Dashboard.processPluginConfigurationUpdateResult(result);
        }, function () {
            Dashboard.hideLoadingMsg();
        });
        return false;
    });
}
