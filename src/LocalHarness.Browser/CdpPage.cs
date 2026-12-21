using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LocalHarness.Browser
{
    /// <summary>
    /// 只读读取当前 ChatGPT 页面。
    /// 自动从最后一条用户消息之后提取助手回复。
    /// </summary>
    public sealed class CdpPage : IDisposable
    {
        private readonly CdpClient _client;
        private int _disposed;

        internal CdpPage(CdpClient client)
        {
            if (client == null)
                throw new ArgumentNullException("client");

            _client = client;
        }

        public async Task<string> ReadPageSummaryAsync(
            CancellationToken token)
        {
            ThrowIfDisposed();

            string title = await EvaluateAsync(
                "document.title", token).ConfigureAwait(false);

            string url = await EvaluateAsync(
                "location.href", token).ConfigureAwait(false);

            string content = await ReadLatestAssistantReplyAsync(
                token).ConfigureAwait(false);

            if (String.IsNullOrWhiteSpace(content))
            {
                content =
                    "暂未提取到最新助手回复。" +
                    "请确认当前对话已经生成助手回答。";
            }

            const int maxContentChars = 200000;

            if (content.Length > maxContentChars)
            {
                content = content.Substring(0, maxContentChars)
                    + "\r\n...[内容已截断]";
            }

            return "Title: " + title + "\r\n"
                + "URL: " + url + "\r\n\r\n"
                + "最新助手回复：\r\n"
                + content;
        }

        /// <summary>
        /// 自动提取最后一条用户消息之后的页面内容。
        /// 只读取 DOM，不执行页面交互。
        /// </summary>
        public async Task<string> ReadLatestAssistantReplyAsync(
            CancellationToken token)
        {
            ThrowIfDisposed();

            return await EvaluateAsync(
                BuildLatestAssistantScript(),
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// 自动识别最后一条用户消息和输入框之间的内容。
        /// 不依赖助手消息的动态 CSS 类名。
        /// </summary>
        private static string BuildLatestAssistantScript()
        {
            return
                "(function() {" +

                "  var main = document.querySelector('main');" +
                "  if (!main) return 'ERROR: MAIN_NOT_FOUND';" +

                "  var users = main.querySelectorAll('.bg-user-message');" +
                "  if (!users.length) return 'ERROR: USER_MESSAGE_NOT_FOUND';" +

                "  var user = users[users.length - 1];" +

                "  if (!user || !user.parentElement) {" +
                "    return 'ERROR: INVALID_USER_NODE';" +
                "  }" +

                "  function isVisible(el) {" +
                "    if (!el) return false;" +
                "    var style = window.getComputedStyle(el);" +
                "    if (style.display === 'none') return false;" +
                "    if (style.visibility === 'hidden') return false;" +
                "    if (Number(style.opacity) === 0) return false;" +
                "    return true;" +
                "  }" +

                "  function findComposer() {" +
                "    var selectors = [" +
                "      'main [contenteditable=\"true\"]'," +
                "      'main [role=\"textbox\"]'," +
                "      'main textarea'" +
                "    ];" +

                "    for (var i = 0; i < selectors.length; i++) {" +
                "      var nodes = main.querySelectorAll(selectors[i]);" +
                "      for (var j = nodes.length - 1; j >= 0; j--) {" +
                "        var node = nodes[j];" +
                "        if (!isVisible(node)) continue;" +
                "        if (node.closest('.bg-user-message')) continue;" +
                "        return node;" +
                "      }" +
                "    }" +
                "    return null;" +
                "  }" +

                "  var composer = findComposer();" +

                "  var range = document.createRange();" +
                "  range.setStartAfter(user);" +

                "  if (composer && user.compareDocumentPosition(composer) & Node.DOCUMENT_POSITION_FOLLOWING) {" +
                "    range.setEndBefore(composer);" +
                "  } else {" +
                "    range.setEndAfter(main.lastChild);" +
                "  }" +

                "  var fragment = range.cloneContents();" +
                "  var container = document.createElement('div');" +
                "  container.appendChild(fragment);" +

                "  var removeSelectors = [" +
                "    'button'," +
                "    'svg'," +
                "    'textarea'," +
                "    'input'," +
                "    '[contenteditable=\"true\"]'," +
                "    '[role=\"textbox\"]'," +
                "    '[aria-hidden=\"true\"]'," +
                "    'script'," +
                "    'style'" +
                "  ];" +

                "  removeSelectors.forEach(function(selector) {" +
                "    container.querySelectorAll(selector).forEach(function(el) {" +
                "      el.remove();" +
                "    });" +
                "  });" +

                "  function getLanguage(code) {" +
                "    var node = code;" +
                "    while (node && node !== container) {" +
                "      var cls = String(node.className || '');" +
                "      var match = cls.match(/language-([a-zA-Z0-9_+#.-]+)/);" +
                "      if (match) return match[1];" +
                "      node = node.parentElement;" +
                "    }" +
                "    return '';" +
                "  }" +

                "  container.querySelectorAll('pre').forEach(function(pre) {" +
                "    var code = pre.querySelector('code');" +
                "    var source = code ? code.textContent : pre.textContent;" +
                "    var language = code ? getLanguage(code) : '';" +
                "    var fence = document.createTextNode(" +
                "      '\\n```' + language + '\\n' +" +
                "      source.replace(/\\s+$/, '') +" +
                "      '\\n```\\n');" +
                "    pre.parentNode.replaceChild(fence, pre);" +
                "  });" +

                "  var text = container.innerText || container.textContent || '';" +

                "  text = text.replace(/\\u00a0/g, ' ');" +
                "  text = text.replace(/[ \\t]+\\n/g, '\\n');" +
                "  text = text.replace(/\\n{3,}/g, '\\n\\n');" +
                "  text = text.trim();" +

                "  if (!text) return 'ERROR: EMPTY_ASSISTANT_CONTENT';" +

                "  return text;" +

                "})()";
        }


        /// <summary>
        /// Sends one prompt after an explicit user action in the LocalHarness UI.
        /// Uses the visible ChatGPT composer and send button; it does not bypass page safeguards.
        /// </summary>
        public async Task<string> SendAndWaitAsync(
            string prompt,
            TimeSpan timeout,
            CancellationToken token)
        {
            ThrowIfDisposed();
            if (String.IsNullOrWhiteSpace(prompt))
                throw new ArgumentException("PROMPT_REQUIRED", "prompt");
            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException("timeout");

            string previous = await ReadLatestAssistantReplyAsync(token).ConfigureAwait(false);
            string script = BuildSendPromptScript(prompt);
            string sendResult = await EvaluateAsync(script, token).ConfigureAwait(false);
            if (!String.Equals(sendResult, "SENT", StringComparison.Ordinal))
                throw new InvalidOperationException("CHATGPT_SEND_FAILED: " + sendResult);

            DateTime deadline = DateTime.UtcNow.Add(timeout);
            string last = String.Empty;
            int stableReads = 0;
            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();
                await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
                string current = await ReadLatestAssistantReplyAsync(token).ConfigureAwait(false);
                if (String.IsNullOrWhiteSpace(current) ||
                    current.StartsWith("ERROR:", StringComparison.Ordinal))
                    continue;

                if (!String.Equals(current, previous, StringComparison.Ordinal))
                {
                    if (String.Equals(current, last, StringComparison.Ordinal))
                        stableReads++;
                    else
                    {
                        last = current;
                        stableReads = 0;
                    }

                    // Three identical reads reduce the chance of returning a partial streaming answer.
                    if (stableReads >= 2)
                        return current;
                }
            }

            throw new TimeoutException("CHATGPT_REPLY_TIMEOUT");
        }

        private static string BuildSendPromptScript(string prompt)
        {
            string encoded = new JavaScriptSerializer().Serialize(prompt);
            return
                "(function() {" +
                " var text = " + encoded + ";" +
                " var selectors = ['main [contenteditable=\\"true\\"]','main [role=\\"textbox\\"]','main textarea'];" +
                " var composer = null;" +
                " for (var i=0;i<selectors.length && !composer;i++) {" +
                "   var nodes=document.querySelectorAll(selectors[i]);" +
                "   for (var j=nodes.length-1;j>=0;j--) {" +
                "     var n=nodes[j]; var r=n.getBoundingClientRect();" +
                "     if (r.width>0 && r.height>0 && !n.closest('.bg-user-message')) { composer=n; break; }" +
                "   }" +
                " }" +
                " if (!composer) return 'COMPOSER_NOT_FOUND';" +
                " composer.focus();" +
                " if (composer.isContentEditable || composer.getAttribute('contenteditable')==='true') {" +
                "   composer.replaceChildren();" +
                "   var selection=window.getSelection(); var range=document.createRange();" +
                "   range.selectNodeContents(composer); selection.removeAllRanges(); selection.addRange(range);" +
                "   if (!document.execCommand('insertText', false, text)) composer.textContent=text;" +
                " } else {" +
                "   var proto=Object.getPrototypeOf(composer);" +
                "   var descriptor=Object.getOwnPropertyDescriptor(proto,'value');" +
                "   if (descriptor && descriptor.set) descriptor.set.call(composer,text); else composer.value=text;" +
                " }" +
                " composer.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:text}));" +
                " composer.dispatchEvent(new Event('change',{bubbles:true}));" +
                " var buttons=[" +
                "   document.querySelector('main button[data-testid=\\"send-button\\"]')," +
                "   document.querySelector('main button[aria-label*=\\"Send\\"]')," +
                "   document.querySelector('main button[aria-label*=\\"发送\\"]')," +
                "   composer.closest('form') && composer.closest('form').querySelector('button[type=\\"submit\\"]')" +
                " ]; var send=null;" +
                " for(var k=0;k<buttons.length;k++) if(buttons[k] && !buttons[k].disabled) {send=buttons[k];break;}" +
                " if(!send) return 'SEND_BUTTON_NOT_FOUND';" +
                " send.click(); return 'SENT';" +
                "})()";
        }

        private async Task<string> EvaluateAsync(
            string expression,
            CancellationToken token)
        {
            ThrowIfDisposed();

            token.ThrowIfCancellationRequested();

            Dictionary<string, object> response =
                await _client.SendAsync(
                    "Runtime.evaluate",
                    new Dictionary<string, object>
                    {
                        { "expression", expression },
                        { "returnByValue", true },
                        { "awaitPromise", true }
                    },
                    token).ConfigureAwait(false);

            ThrowIfDisposed();

            if (response == null)
                throw new InvalidOperationException(
                    "CDP_RESPONSE_NULL");

            object resultObj;

            if (!response.TryGetValue("result", out resultObj))
            {
                throw new InvalidOperationException(
                    "CDP_RESULT_MISSING");
            }

            Dictionary<string, object> result =
                resultObj as Dictionary<string, object>;

            if (result == null)
            {
                throw new InvalidOperationException(
                    "CDP_RESULT_INVALID");
            }

            object exception;

            if (result.TryGetValue("exceptionDetails", out exception)
                && exception != null)
            {
                throw new InvalidOperationException(
                    "PAGE_EVALUATION_FAILED: "
                    + Convert.ToString(exception));
            }

            object remoteObj;

            if (!result.TryGetValue("result", out remoteObj))
                return String.Empty;

            Dictionary<string, object> remote =
                remoteObj as Dictionary<string, object>;

            if (remote == null)
                return String.Empty;

            object value;

            if (!remote.TryGetValue("value", out value)
                || value == null)
            {
                return String.Empty;
            }

            return Convert.ToString(value);
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                throw new ObjectDisposedException("CdpPage");
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _client.Dispose();
        }
    }
}