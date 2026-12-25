// 富文本备注编辑器（contenteditable）：加粗 / 斜体 / 下划线 / 插图 / 清除格式。
// 图片经受保护的 /api/uploads 上传：同源 fetch 自动携带登录 Cookie，
// 并附加自定义头 X-Requested-With（跨站表单无法伪造自定义头）防 CSRF。
// 回填内容先经 sanitize（DOMParser 独立文档解析，不执行脚本）再写入编辑器，
// 与服务端入库清洗、界面层渲染清洗构成三层防御（防存储型 XSS）。
window.richnote = {
    // 白名单标签：与后端 HtmlText.Sanitize 保持一致（IMG 仅保留站内上传或 http(s) 的 src）
    ALLOWED: {
        P: 1, BR: 1, B: 1, STRONG: 1, I: 1, EM: 1, U: 1, S: 1, STRIKE: 1,
        OL: 1, UL: 1, LI: 1, BLOCKQUOTE: 1, H1: 1, H2: 1, H3: 1,
        A: 1, CODE: 1, PRE: 1, SPAN: 1, DIV: 1, HR: 1, IMG: 1
    },

    sanitize: function (html) {
        const doc = new DOMParser().parseFromString(String(html || ''), 'text/html');
        const allowed = this.ALLOWED;
        (function walk(node) {
            Array.prototype.forEach.call(node.childNodes, function (ch) {
                if (ch.nodeType === 1) {
                    walk(ch);
                    if (!allowed[ch.tagName]) {
                        // 不在白名单的标签：剥壳保留内容；script / style 整棵丢弃
                        if (ch.tagName === 'SCRIPT' || ch.tagName === 'STYLE') { ch.remove(); return; }
                        const parent = ch.parentNode;
                        while (ch.firstChild) parent.insertBefore(ch.firstChild, ch);
                        ch.remove();
                        return;
                    }
                    Array.prototype.forEach.call(ch.attributes, function (a) {
                        const n = a.name.toLowerCase(), v = String(a.value || '');
                        let keep = false;
                        if (ch.tagName === 'A' && n === 'href' && /^\s*(https?:|mailto:)/i.test(v)) keep = true;
                        if (ch.tagName === 'A' && (n === 'target' || n === 'rel')) keep = true;
                        if (ch.tagName === 'IMG' && n === 'src' && /^\s*(\/api\/uploads\/|https?:)/i.test(v)) keep = true;
                        if (ch.tagName === 'IMG' && (n === 'alt' || n === 'width' || n === 'height')) keep = true;
                        if (!keep) ch.removeAttribute(a.name);
                    });
                } else if (ch.nodeType === 8) {
                    ch.remove(); // 注释节点
                }
            });
        })(doc.body);
        return doc.body.innerHTML;
    },

    init: function (editor, fileInput, dotnetRef, initialHtml) {
        editor.innerHTML = window.richnote.sanitize(initialHtml);
        let timer = null;
        const report = function () {
            clearTimeout(timer);
            timer = setTimeout(function () {
                dotnetRef.invokeMethodAsync('OnEditorChange', editor.innerHTML);
            }, 300);
        };
        editor.addEventListener('input', report);
        editor.addEventListener('blur', function () {
            clearTimeout(timer);
            dotnetRef.invokeMethodAsync('OnEditorChange', editor.innerHTML);
        });
        editor._richnoteReport = report;

        fileInput.addEventListener('change', function () {
            const file = fileInput.files && fileInput.files[0];
            fileInput.value = '';
            if (!file) return;
            dotnetRef.invokeMethodAsync('OnUploadStart');
            const fd = new FormData();
            fd.append('file', file);
            fetch('/api/uploads', {
                method: 'POST',
                body: fd,
                headers: { 'X-Requested-With': 'XMLHttpRequest' }
            }).then(function (resp) {
                if (!resp.ok) {
                    return resp.text().then(function (msg) {
                        throw new Error(msg || ('上传失败（' + resp.status + '）'));
                    });
                }
                return resp.json();
            }).then(function (data) {
                editor.focus();
                document.execCommand('insertImage', false, data.url);
                report();
                dotnetRef.invokeMethodAsync('OnUploadDone', '');
            }).catch(function (err) {
                dotnetRef.invokeMethodAsync('OnUploadDone', String((err && err.message) || err));
            });
        });
    },

    setContent: function (editor, html) {
        editor.innerHTML = window.richnote.sanitize(html);
    },

    exec: function (editor, cmd) {
        editor.focus();
        document.execCommand(cmd, false, null);
        if (editor._richnoteReport) editor._richnoteReport();
    },

    pickFile: function (fileInput) {
        fileInput.click();
    }
};
