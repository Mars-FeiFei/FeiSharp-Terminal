/* FeiSharp .far archive viewer - shared by community.html and chat.html.
   Handles gzip decompression, source browsing and .far download. */
(function (global) {
  "use strict";

  var registry = Object.create(null);
  var modal = null;
  var current = null;

  function esc(v) {
    return String(v == null ? "" : v)
      .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;").replace(/'/g, "&#39;");
  }

  function sizeText(n) {
    n = Number(n) || 0;
    return n < 1024 ? n + " B"
      : n < 1024 * 1024 ? (n / 1024).toFixed(1) + " KB"
      : (n / (1024 * 1024)).toFixed(1) + " MB";
  }

  function kindOf(path) {
    var lower = String(path || "").toLowerCase();
    if (lower.endsWith(".feiproj")) return "project";
    if (lower.endsWith(".cs") || lower.endsWith(".csproj") || lower.endsWith(".sln")) return "csharp";
    if (lower.endsWith(".fsc") || lower.endsWith(".fsc1") || lower.endsWith(".feiform")) return "feisharp";
    if (lower.endsWith(".json")) return "json";
    if (lower.endsWith(".md") || lower.endsWith(".txt")) return "doc";
    return "text";
  }

  /* Lightweight syntax highlighting. Input is already escaped. */
  function highlight(escaped, kind) {
    if (kind === "project" || kind === "json") {
      return escaped
        .replace(/(&quot;[^&]*?&quot;)(\s*:)/g, '<span class="fv-key">$1</span>$2')
        .replace(/:\s*(&quot;[^&]*?&quot;)/g, ': <span class="fv-str">$1</span>')
        .replace(/:\s*(-?\d+(?:\.\d+)?|true|false|null)\b/g, ': <span class="fv-num">$1</span>');
    }
    if (kind === "csharp" || kind === "feisharp") {
      var kw = /\b(public|private|protected|internal|static|class|struct|interface|namespace|using|void|int|string|bool|var|new|return|if|else|for|foreach|while|try|catch|throw|null|true|false|function|import|print|const|let|this|get|set|async|await|override|virtual|abstract|sealed|partial|record)\b/g;
      var out = escaped.replace(/(\/\/[^\n]*|\/\*[\s\S]*?\*\/)/g, '<span class="fv-com">$1</span>');
      out = out.replace(/(&quot;[^&]*?&quot;|&#39;[^&]*?&#39;)/g, '<span class="fv-str">$1</span>');
      out = out.replace(kw, '<span class="fv-kw">$1</span>');
      return out;
    }
    return escaped;
  }

  function lineNumbers(text) {
    var lines = text.replace(/\r\n?/g, "\n").split("\n");
    return lines.map(function (line, i) {
      return '<div class="fv-line"><span class="fv-ln">' + (i + 1) + '</span><span class="fv-code">' + line + '</span></div>';
    }).join("");
  }

  async function decompressGzipBase64(b64) {
    if (typeof DecompressionStream === "undefined") {
      throw new Error("当前浏览器不支持 gzip 解压，请用新版 Edge / Chrome 打开");
    }
    var bin = atob(b64);
    var bytes = new Uint8Array(bin.length);
    for (var i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
    var ds = new DecompressionStream("gzip");
    var stream = new Blob([bytes]).stream().pipeThrough(ds);
    return await new Response(stream).text();
  }

  async function readArchive(attachment) {
    var doc = JSON.parse(attachment.far);
    if (doc.format !== "FeiSharpArchive") throw new Error("不是有效的 .far 归档");
    var files;
    if (doc.payload) {
      var raw = await decompressGzipBase64(doc.payload);
      files = JSON.parse(raw);
    } else {
      files = doc.files || [];
    }
    return { header: doc, files: files };
  }

  function ensureModal() {
    if (modal) return modal;
    var style = document.createElement("style");
    style.textContent = [
      ".fv-overlay{position:fixed;inset:0;z-index:60;display:grid;place-items:center;padding:22px;background:rgba(4,7,15,.78);backdrop-filter:blur(10px)}",
      ".fv-overlay[hidden]{display:none}",
      ".fv-modal{width:min(1080px,100%);height:min(720px,92vh);display:flex;flex-direction:column;border-radius:20px;overflow:hidden;",
        "border:1px solid rgba(140,165,220,.24);background:linear-gradient(180deg,#151d35,#0c1223);box-shadow:0 26px 80px rgba(0,0,0,.6)}",
      ".fv-head{padding:16px 20px;border-bottom:1px solid rgba(140,165,220,.16);display:flex;align-items:center;gap:14px;flex-wrap:wrap}",
      ".fv-title{font-size:17px;font-weight:700;color:#eaf0ff}",
      ".fv-meta{font-size:11px;color:#93a0c4}",
      ".fv-head-actions{margin-left:auto;display:flex;gap:8px}",
      ".fv-btn{padding:8px 14px;border-radius:10px;border:1px solid rgba(124,156,255,.45);background:rgba(124,156,255,.14);color:#dce6ff;cursor:pointer;font-size:12px}",
      ".fv-btn:hover{background:rgba(124,156,255,.28)}",
      ".fv-btn.primary{border-color:rgba(124,156,255,.7);background:linear-gradient(135deg,rgba(124,156,255,.55),rgba(176,108,255,.5));color:#fff}",
      ".fv-body{flex:1;display:grid;grid-template-columns:280px 1fr;min-height:0}",
      ".fv-files{overflow:auto;border-right:1px solid rgba(140,165,220,.16);padding:12px}",
      ".fv-file{display:flex;align-items:center;gap:8px;width:100%;text-align:left;padding:9px 10px;margin-bottom:4px;border-radius:10px;",
        "border:1px solid transparent;background:transparent;color:#c9d5f5;cursor:pointer;font-size:12px;font-family:Consolas,'Courier New',monospace}",
      ".fv-file:hover{background:rgba(255,255,255,.05)}",
      ".fv-file.active{background:rgba(124,156,255,.18);border-color:rgba(124,156,255,.45);color:#fff}",
      ".fv-tag{margin-left:auto;font-size:9px;padding:2px 6px;border-radius:6px;border:1px solid rgba(140,165,220,.3);color:#93a0c4;flex:0 0 auto}",
      ".fv-tag.project{color:#4ee6b6;border-color:rgba(78,230,182,.5)}",
      ".fv-tag.feisharp{color:#b06cff;border-color:rgba(176,108,255,.5)}",
      ".fv-tag.csharp{color:#7c9cff;border-color:rgba(124,156,255,.5)}",
      ".fv-source{overflow:auto;padding:14px 0;background:rgba(5,9,20,.6);min-width:0}",
      ".fv-line{display:flex;font-family:Consolas,'Courier New',monospace;font-size:12.5px;line-height:1.6;white-space:pre}",
      ".fv-line:hover{background:rgba(255,255,255,.035)}",
      ".fv-ln{flex:0 0 52px;text-align:right;padding-right:14px;color:#5c6a91;user-select:none}",
      ".fv-code{color:#d7e0ff;padding-right:20px}",
      ".fv-kw{color:#c792ea}.fv-str{color:#c3e88d}.fv-com{color:#6b7ba5;font-style:italic}",
      ".fv-key{color:#82aaff}.fv-num{color:#f78c6c}",
      ".fv-empty{padding:40px;color:#93a0c4;text-align:center}",
      ".fv-err{padding:16px 20px;color:#ff9b9b;font-size:13px}",
      "@media(max-width:720px){.fv-body{grid-template-columns:130px 1fr}.fv-ln{flex-basis:36px}}"
    ].join("");
    document.head.appendChild(style);

    modal = document.createElement("div");
    modal.className = "fv-overlay";
    modal.hidden = true;
    modal.innerHTML =
      '<div class="fv-modal">' +
        '<div class="fv-head">' +
          '<div><div class="fv-title" id="fvTitle">.far Archive</div>' +
          '<div class="fv-meta" id="fvMeta"></div></div>' +
          '<div class="fv-head-actions">' +
            '<button class="fv-btn primary" id="fvDownload">下载 .far</button>' +
            '<button class="fv-btn" id="fvClose">关闭</button>' +
          '</div>' +
        '</div>' +
        '<div class="fv-body">' +
          '<div class="fv-files" id="fvFiles"></div>' +
          '<div class="fv-source" id="fvSource"><div class="fv-empty">选择左侧文件查看源代码</div></div>' +
        '</div>' +
      '</div>';
    document.body.appendChild(modal);

    modal.addEventListener("click", function (e) { if (e.target === modal) close(); });
    document.getElementById("fvClose").addEventListener("click", close);
    document.getElementById("fvDownload").addEventListener("click", function () {
      if (current) download(current);
    });
    document.getElementById("fvFiles").addEventListener("click", function (e) {
      var btn = e.target.closest(".fv-file");
      if (!btn || !current) return;
      showFile(parseInt(btn.dataset.index, 10));
    });
    return modal;
  }

  function showFile(index) {
    if (!current || !current.files[index]) return;
    var file = current.files[index];
    var kind = kindOf(file.path);
    document.querySelectorAll(".fv-file").forEach(function (b) {
      b.classList.toggle("active", parseInt(b.dataset.index, 10) === index);
    });
    var box = document.getElementById("fvSource");
    var text = String(file.content == null ? "" : file.content);
    if (!text.trim()) {
      box.innerHTML = '<div class="fv-empty">（空文件）</div>';
    } else {
      box.innerHTML = lineNumbers(highlight(esc(text), kind));
    }
    box.scrollTop = 0;
  }

  async function open(attachment) {
    if (!attachment || !attachment.far) return;
    ensureModal();
    current = attachment;
    document.getElementById("fvTitle").textContent = attachment.archiveName || attachment.name || ".far Archive";
    document.getElementById("fvMeta").textContent = "加载中...";
    document.getElementById("fvFiles").innerHTML = "";
    document.getElementById("fvSource").innerHTML = '<div class="fv-empty">正在解压归档...</div>';
    modal.hidden = false;
    try {
      var parsed = await readArchive(attachment);
      var list = parsed.files.slice().sort(function (a, b) {
        return String(a.path).localeCompare(String(b.path));
      });
      document.getElementById("fvMeta").textContent =
        (parsed.header.name || attachment.name || "Archive") + " · " + list.length + " 个文件 · " +
        sizeText(parsed.header.totalSize) + " 源码 · gzip 压缩";
      document.getElementById("fvFiles").innerHTML = list.length ? list.map(function (f, i) {
        var kind = kindOf(f.path);
        var tag = kind === "project" ? "feiproj" : kind === "feisharp" ? "FeiSharp"
          : kind === "csharp" ? "C#" : kind === "json" ? "JSON" : "text";
        return '<button class="fv-file" data-index="' + i + '">' +
          '<span>' + esc(f.path) + '</span><span class="fv-tag ' + kind + '">' + tag + '</span></button>';
      }).join("") : '<div class="fv-empty">归档为空</div>';
      // preserve sorted order for showFile
      current.files = list;
      if (list.length) showFile(0);
      else document.getElementById("fvSource").innerHTML = '<div class="fv-empty">归档中没有文件</div>';
    } catch (e) {
      document.getElementById("fvMeta").textContent = "无法读取归档";
      document.getElementById("fvSource").innerHTML = '<div class="fv-err">' + esc(e && e.message ? e.message : e) + '</div>';
    }
  }

  function close() { if (modal) modal.hidden = true; }

  function download(attachment) {
    if (!attachment || !attachment.far) return;
    var blob = new Blob([attachment.far], { type: "application/json" });
    var url = URL.createObjectURL(blob);
    var a = document.createElement("a");
    a.href = url;
    a.download = attachment.name || "project.far";
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(function () { URL.revokeObjectURL(url); }, 2000);
  }

  function register(key, attachment) { if (attachment && attachment.far) registry[key] = attachment; return key; }
  function openByKey(key) { if (registry[key]) open(registry[key]); }
  function downloadByKey(key) { if (registry[key]) download(registry[key]); }

  global.FarViewer = {
    register: register,
    open: open,
    download: download,
    openByKey: openByKey,
    downloadByKey: downloadByKey,
    sizeText: sizeText,
    esc: esc
  };
})(window);
