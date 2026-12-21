using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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

            string content = await ReadConversationTranscriptAsync(
                token).ConfigureAwait(false);

            // 页面 DOM 结构可能随 ChatGPT 更新；完整会话选择器不可用时，
            // 回退到已有的最新助手回复提取器，并在结果中明确标识。
            if (String.IsNullOrWhiteSpace(content) ||
                content.StartsWith("ERROR:", StringComparison.Ordinal))
            {
                string extractionError = String.IsNullOrWhiteSpace(content)
                    ? "未返回内容"
                    : content;
                string fallback = await ReadLatestAssistantReplyAsync(token).ConfigureAwait(false);
                content = "完整会话提取不可用（原因：" + extractionError +
                    "），已回退到最新助手回复。\r\n" + fallback;
            }

            if (String.IsNullOrWhiteSpace(content))
            {
                content =
                    "暂未提取到最新助手回复。" +
                    "请确认当前对话已经生成助手回答。";
            }

            const int maxContentChars = 500000;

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
        /// 提取当前对话中 DOM 可见的用户与助手消息，保留代码块并附带角色和序号。
        /// 不读取隐藏状态、Cookie 或网络请求内容。
        /// </summary>
        public async Task<string> ReadConversationTranscriptAsync(CancellationToken token)
        {
            ThrowIfDisposed();
            return await EvaluateAsync(BuildConversationTranscriptScript(), token).ConfigureAwait(false);
        }

        private static string BuildConversationTranscriptScript()
        {
            return
                "(function() {" +
                " var main=document.querySelector('main');" +
                " if(!main) return 'ERROR: MAIN_NOT_FOUND';" +
                " var nodes=main.querySelectorAll('[data-message-author-role=\"user\"],[data-message-author-role=\"assistant\"]');" +
                " if(!nodes.length) return 'ERROR: MESSAGE_NODES_NOT_FOUND';" +
                " function clean(node) {" +
                "  var box=node.cloneNode(true);" +
                "  box.querySelectorAll('button,svg,textarea,input,[contenteditable=\"true\"],[role=\"textbox\"],[aria-hidden=\"true\"],script,style').forEach(function(e){e.remove();});" +
                "  box.querySelectorAll('pre').forEach(function(pre){" +
                "   var code=pre.querySelector('code'); var source=code?code.textContent:pre.textContent;" +
                "   var lang=''; var n=code;" +
                "   while(n && n!==box){var m=String(n.className||'').match(/language-([a-zA-Z0-9_+#.-]+)/);if(m){lang=m[1];break;}n=n.parentElement;}" +
                "   pre.parentNode.replaceChild(document.createTextNode('\\n[CODE '+lang+']\\n'+source.replace(/\\s+$/,'')+'\\n[/CODE]\\n'),pre);" +
                "  });" +
                "  return (box.innerText||box.textContent||'').replace(/\\u00a0/g,' ').replace(/[ \\t]+\\n/g,'\\n').replace(/\\n{3,}/g,'\\n\\n').trim();" +
                " }" +
                " var out=[]; var count=0; var total=0;" +
                " for(var i=0;i<nodes.length;i++){" +
                "  var role=nodes[i].getAttribute('data-message-author-role')||'unknown';" +
                "  var body=clean(nodes[i]); if(!body) continue;" +
                "  count++; total+=body.length;" +
                "  out.push('['+count+'] '+(role==='assistant'?'助手':'用户')+'（'+role+'，'+body.length+' 字符）\\n'+body);" +
                " }" +
                " if(!out.length) return 'ERROR: EMPTY_CONVERSATION';" +
                " return '消息数：'+count+'\\n提取字符数：'+total+'\\n\\n'+out.join('\\n\\n'+'='.repeat(72)+'\\n\\n');" +
                "})()";
        }

        /// <summary>
        /// 由用户在本地界面明确点击后发送单条任务，并等待新回复稳定。
        /// 不读取登录凭据；仅操作当前已登录页面的输入框。
        /// </summary>
        public async Task<string> SendAndWaitForReplyAsync(
            string message, TimeSpan timeout, CancellationToken token)
        {
            ThrowIfDisposed();
            if (String.IsNullOrWhiteSpace(message))
                throw new ArgumentException("任务内容不能为空。", "message");
            if (message.Length > 50000)
                throw new ArgumentOutOfRangeException("message", "单条任务不能超过 50000 个字符。");
            if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(10))
                throw new ArgumentOutOfRangeException("timeout");

            string baseline = await ReadLatestAssistantReplyAsync(token).ConfigureAwait(false);
            string encoded = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(message);
            string script =
                "(async function() {" +
                " var text = " + encoded + ";" +
                " var main = document.querySelector('main') || document.body;" +
                " if (!main) return 'ERROR: MAIN_NOT_FOUND';" +
                " var selectors = ['main [contenteditable=\"true\"]','main textarea','main [role=\"textbox\"]','[contenteditable=\"true\"]','textarea'];" +
                " var editor = null;" +
                " for (var i=0;i<selectors.length && !editor;i++) {" +
                "  var nodes=document.querySelectorAll(selectors[i]);" +
                "  for(var j=nodes.length-1;j>=0;j--) {" +
                "   var n=nodes[j]; var r=n.getBoundingClientRect(); var st=window.getComputedStyle(n);" +
                "   if(r.width>0 && r.height>0 && st.visibility!=='hidden' && st.display!=='none' && !n.disabled && n.getAttribute('aria-disabled')!=='true') { editor=n; break; }" +
                "  }" +
                " }" +
                " if(!editor) return 'ERROR: COMPOSER_NOT_FOUND';" +
                " editor.focus();" +
                " if(editor.tagName==='TEXTAREA' || editor.tagName==='INPUT') {" +
                "  var proto=editor.tagName==='TEXTAREA'?HTMLTextAreaElement.prototype:HTMLInputElement.prototype;" +
                "  var desc=Object.getOwnPropertyDescriptor(proto,'value');" +
                "  if(desc && desc.set) desc.set.call(editor,text); else editor.value=text;" +
                "  editor.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:text}));" +
                " } else {" +
                "  try { document.execCommand('selectAll',false,null); document.execCommand('insertText',false,text); } catch(e) {}" +
                "  if((editor.innerText||editor.textContent||'').trim()!==text.trim()) {" +
                "   editor.replaceChildren(document.createTextNode(text));" +
                "   editor.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:text}));" +
                "  }" +
                " }" +
                " editor.dispatchEvent(new Event('change',{bubbles:true}));" +
                " await new Promise(function(resolve){setTimeout(resolve,350);});" +
                " function visible(b){var r=b.getBoundingClientRect(),s=window.getComputedStyle(b);return r.width>0&&r.height>0&&s.display!=='none'&&s.visibility!=='hidden';}" +
                " function enabled(b){return !b.disabled&&b.getAttribute('aria-disabled')!=='true'&&b.getAttribute('data-disabled')!=='true';}" +
                " function label(b){return ((b.getAttribute('aria-label')||'')+' '+(b.getAttribute('title')||'')+' '+(b.getAttribute('data-testid')||'')+' '+(b.innerText||'')).toLowerCase();}" +
                " var form=editor.closest('form'); var send=null; var candidates=[];" +
                " if(form) {" +
                "  var fb=form.querySelectorAll('button[type=\"submit\"],[data-testid*=\"send\"],button[aria-label],button[title]');" +
                "  for(var a=fb.length-1;a>=0;a--){var x=fb[a];if(visible(x)){candidates.push(x);if(enabled(x)&&(/send|submit|发送|提交|送出/.test(label(x))||x.type==='submit'||/send-button/.test(label(x)))){send=x;break;}}}" +
                " }" +
                " if(!send) {" +
                "  var all=document.querySelectorAll('main button[type=\"submit\"],main [data-testid*=\"send\"],main button[aria-label],main button[title]');" +
                "  for(var k=all.length-1;k>=0;k--){var b=all[k];if(visible(b)){candidates.push(b);if(enabled(b)&&(/send|submit|发送|提交|送出/.test(label(b))||b.type==='submit'||/send-button/.test(label(b)))){send=b;break;}}}" +
                " }" +
                " if(!send && form){var submits=form.querySelectorAll('button[type=\"submit\"],input[type=\"submit\"]');for(var z=submits.length-1;z>=0;z--){if(visible(submits[z])&&enabled(submits[z])){send=submits[z];break;}}}" +
                " if(!send) {" +
                "  var info=[]; for(var q=0;q<Math.min(candidates.length,8);q++){var c=candidates[q];info.push((label(c)||'(无标签)').slice(0,80)+' disabled='+!!c.disabled+' type='+(c.type||''));}" +
                "  return 'ERROR: SEND_BUTTON_NOT_FOUND; form='+(!!form)+'; editor='+editor.tagName+'; visibleCandidates='+info.join(' || ');" +
                " }" +
                " if(!enabled(send)) return 'ERROR: SEND_BUTTON_DISABLED; label='+label(send).slice(0,120);" +
                " send.click(); return 'OK';" +
                "})()";

            string sendResult = await EvaluateAsync(script, token).ConfigureAwait(false);
            if (!String.Equals(sendResult, "OK", StringComparison.Ordinal))
                throw new InvalidOperationException("MESSAGE_SEND_FAILED: " + sendResult);

            DateTime deadline = DateTime.UtcNow.Add(timeout);
            string last = String.Empty;
            int stableCount = 0;
            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();
                string current = await ReadLatestAssistantReplyAsync(token).ConfigureAwait(false);
                if (!String.IsNullOrWhiteSpace(current) &&
                    !current.StartsWith("ERROR:", StringComparison.Ordinal) &&
                    !String.Equals(current, baseline, StringComparison.Ordinal) &&
                    !String.Equals(current, last, StringComparison.Ordinal))
                {
                    last = current;
                    stableCount = 0;
                }
                else if (!String.IsNullOrWhiteSpace(last) &&
                         String.Equals(current, last, StringComparison.Ordinal))
                {
                    stableCount++;
                    if (stableCount >= 3)
                        return last;
                }
                await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
            if (!String.IsNullOrWhiteSpace(last))
                throw new TimeoutException("助手回复未能在限定时间内稳定完成；当前已提取到部分内容。");
            throw new TimeoutException("等待助手回复超时。");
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