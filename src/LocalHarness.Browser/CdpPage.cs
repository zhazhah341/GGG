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

        public async Task<string> ReadCurrentUrlAsync(CancellationToken token)
        {
            ThrowIfDisposed();
            return await EvaluateAsync("location.href", token).ConfigureAwait(false);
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
                // ChatGPT may keep a zero-sized/hidden MAIN mounted while the live UI is under #root.
                " function isVisible(el){for(var p=el;p&&p!==document.documentElement;p=p.parentElement){var st=window.getComputedStyle(p);if(st.display==='none'||st.visibility==='hidden'||st.visibility==='collapse'||p.getAttribute('aria-hidden')==='true')return false;}return true;}" +
                " function hasBox(el){var r=el.getBoundingClientRect();return r.width>0&&r.height>0;}" +
                " var mainCandidates=Array.prototype.slice.call(document.querySelectorAll('main')).filter(function(x){return isVisible(x)&&hasBox(x);});" +
                " var main=mainCandidates.length?mainCandidates[mainCandidates.length-1]:null;" +
                " var mainSource=main?'visible-main':'root-fallback';" +
                " if(!main){var appRoot=document.getElementById('root');if(appRoot&&isVisible(appRoot)&&hasBox(appRoot))main=appRoot;}" +
                " if(!main)return 'ERROR: MAIN_NOT_FOUND; mains='+document.querySelectorAll('main').length+'; root='+!!document.getElementById('root');" +
                // Prefer the currently visible conversation root; hidden previous threads
                // can remain mounted in the SPA DOM after switching chats.
                " function isVisible(el){for(var p=el;p&&p!==document.documentElement;p=p.parentElement){var st=window.getComputedStyle(p);if(st.display==='none'||st.visibility==='hidden'||st.visibility==='collapse'||p.getAttribute('aria-hidden')==='true')return false;}return true;}" +
                " var roots=Array.prototype.slice.call(main.querySelectorAll('[data-thread-find-target=\"conversation\"]')).filter(isVisible);" +
                " var scope=roots.length?roots[roots.length-1]:main;" +
                " var selectors=['[data-chatgpt-search-unit-key$=\":user\"],[data-chatgpt-search-unit-key$=\":assistant\"]','[data-content-search-unit-key$=\":user\"],[data-content-search-unit-key$=\":assistant\"]','[data-message-author-role=\"user\"],[data-message-author-role=\"assistant\"]'];" +
                " var nodes=[]; var usedSelector='';" +
                " for(var si=0;si<selectors.length;si++){nodes=Array.prototype.slice.call(scope.querySelectorAll(selectors[si])).filter(isVisible);if(nodes.length){usedSelector=selectors[si];break;}}" +
                " if(!nodes.length && scope!==main){for(var sm=0;sm<selectors.length;sm++){nodes=Array.prototype.slice.call(main.querySelectorAll(selectors[sm])).filter(isVisible);if(nodes.length){usedSelector=selectors[sm]+' [main fallback]';break;}}}" +
                " if(!nodes.length) {" +
                "  var rootsAll=Array.prototype.slice.call(main.querySelectorAll('[data-thread-find-target=\\\"conversation\\\"]'));function visibilityTrace(el){var chain=[];for(var p=el;p&&p!==document.documentElement;p=p.parentElement){var st=window.getComputedStyle(p);var rect=p.getBoundingClientRect();chain.push({tag:p.tagName,id:p.id||'',testid:p.getAttribute('data-testid')||'',role:p.getAttribute('role')||'',ariaHidden:p.getAttribute('aria-hidden'),hidden:p.hidden,display:st.display,visibility:st.visibility,opacity:st.opacity,width:Math.round(rect.width),height:Math.round(rect.height),textLength:(p.innerText||'').length});}return chain;}var selectorStats=selectors.map(function(s){var all=Array.prototype.slice.call(scope.querySelectorAll(s));var inMain=Array.prototype.slice.call(main.querySelectorAll(s));return {selector:s,scopeCount:all.length,scopeVisible:all.filter(isVisible).length,mainCount:inMain.length,mainVisible:inMain.filter(isVisible).length,sample:all.slice(0,2).map(function(n){return {tag:n.tagName,attrs:{chatgpt:n.getAttribute('data-chatgpt-search-unit-key'),content:n.getAttribute('data-content-search-unit-key'),turn:n.getAttribute('data-turn-key'),role:n.getAttribute('data-message-author-role')},textLength:(n.innerText||'').length,chain:visibilityTrace(n)};})};});var rootStats=rootsAll.map(function(r,i){return {index:i,visible:isVisible(r),textLength:(r.innerText||'').length,start:(r.innerText||'').slice(0,160),chain:visibilityTrace(r),turnKeys:r.querySelectorAll('[data-turn-key]').length,chatgptUnits:r.querySelectorAll('[data-chatgpt-search-unit-key]').length,contentUnits:r.querySelectorAll('[data-content-search-unit-key]').length,htmlStart:(r.innerHTML||'').slice(0,300)};});var diag={url:location.href,title:document.title,mainSource:mainSource,mainRect:(function(){var r=main.getBoundingClientRect();return {width:r.width,height:r.height};})(),scopeIsMain:scope===main,scopeTag:scope.tagName,scopeTextLength:(scope.innerText||'').length,scopeStart:(scope.innerText||'').slice(0,300),selectorStats:selectorStats,rootStats:rootStats,mainChildren:main.children.length,conversationRoots:rootsAll.length,turnKeys:main.querySelectorAll('[data-turn-key]').length,chatgptUser:main.querySelectorAll('[data-chatgpt-search-unit-key$=\\\":user\\\"]').length,chatgptAssistant:main.querySelectorAll('[data-chatgpt-search-unit-key$=\\\":assistant\\\"]').length,contentUser:main.querySelectorAll('[data-content-search-unit-key$=\\\":user\\\"]').length,contentAssistant:main.querySelectorAll('[data-content-search-unit-key$=\\\":assistant\\\"]').length,userBubbles:main.querySelectorAll('[data-user-message-bubble=\\\"true\\\"]').length,assistantMarkdown:main.querySelectorAll('[data-markdown-text-style=\\\"assistant-message\\\"]').length,mainTextLength:(main.innerText||'').length,mainStart:(main.innerText||'').slice(0,500)};" +
                "  return 'ERROR: MESSAGE_NODES_NOT_FOUND '+JSON.stringify(diag);" +
                " }" +
                " function roleOf(node){var key=node.getAttribute('data-chatgpt-search-unit-key')||node.getAttribute('data-content-search-unit-key')||'';var m=key.match(/:(user|assistant)$/);return m?m[1]:(node.getAttribute('data-message-author-role')||'');}" +
                " function contentOf(node,role){" +
                "  if(role==='assistant') return node.matches('[data-markdown-text-style=\"assistant-message\"]')?node:(node.querySelector('[data-markdown-text-style=\"assistant-message\"]')||node.querySelector('[data-response-body]')||node);" +
                "  return node.matches('[data-user-message-bubble=\"true\"]')?node:(node.querySelector('[data-user-message-bubble=\"true\"]')||node);" +
                " }" +
                " function clean(node,role) {" +
                "  var source=contentOf(node,role);var box=source.cloneNode(true);" +
                "  box.querySelectorAll('button,svg,textarea,input,[contenteditable=\"true\"],[role=\"textbox\"],[aria-hidden=\"true\"],script,style').forEach(function(e){e.remove();});" +
                "  function md(n,depth){" +
                "   if(n.nodeType===3)return n.nodeValue.replace(/\u00a0/g,' ');" +
                "   if(n.nodeType!==1)return '';var tag=n.tagName.toLowerCase();" +
                "   if(tag==='br')return '\\n';" +
                "   if(tag==='pre'){var c=n.querySelector('code');var src=c?c.textContent:n.textContent;var cls=c?String(c.className||''):'';var p=n;while(!/language-/.test(cls)&&p&&p!==box){p=p.parentElement;if(p&&p!==box)cls+=' '+String(p.className||'');}var lm=cls.match(/language-([a-zA-Z0-9_+#.-]+)/);var fence=String.fromCharCode(96).repeat(3);while(src.indexOf(fence)>=0)fence+=String.fromCharCode(96);return '\\n\\n'+fence+(lm?lm[1]:'')+'\\n'+src.replace(/\\s+$/,'')+'\\n'+fence+'\\n\\n';}" +
                "   if(tag==='table'){var rows=Array.prototype.slice.call(n.querySelectorAll('tr'));var matrix=rows.map(function(r){return Array.prototype.slice.call(r.children).filter(function(c){return c.tagName==='TH'||c.tagName==='TD';}).map(function(c){return (c.innerText||c.textContent||'').replace(/\\s+/g,' ').trim().replace(/\\|/g,'\\\\|');});}).filter(function(r){return r.length;});if(!matrix.length)return '';var width=Math.max.apply(null,matrix.map(function(r){return r.length;}));matrix=matrix.map(function(r){while(r.length<width)r.push('');return r;});var rowText=function(r){return '| '+r.join(' | ')+' |';};var separator='| '+matrix[0].map(function(){return '---';}).join(' | ')+' |';return '\\n\\n'+rowText(matrix[0])+'\\n'+separator+(matrix.length>1?'\\n'+matrix.slice(1).map(rowText).join('\\n'):'')+'\\n\\n';}" +
                "   if(tag==='code')return String.fromCharCode(96)+n.textContent.replace(new RegExp(String.fromCharCode(96),'g'),'\\\\'+String.fromCharCode(96)).replace(/\\n/g,' ')+String.fromCharCode(96);" +
                "   var children='';for(var i=0;i<n.childNodes.length;i++)children+=md(n.childNodes[i],depth+(tag==='ul'||tag==='ol'?1:0));" +
                "   if(/^h[1-6]$/.test(tag))return '\\n\\n'+'#'.repeat(Number(tag.substring(1)))+' '+children.trim()+'\\n\\n';" +
                "   if(tag==='strong'||tag==='b')return '**'+children+'**';" +
                "   if(tag==='em'||tag==='i')return '*'+children+'*';" +
                "   if(tag==='del'||tag==='s')return '~~'+children+'~~';" +
                "   if(tag==='a'){var href=n.getAttribute('href');return href?'['+children+']('+href+')':children;}" +
                "   if(tag==='blockquote')return '\\n\\n'+children.trim().split('\\n').map(function(x){return x?'> '+x:'>';}).join('\\n')+'\\n\\n';" +
                "   if(tag==='li'){var list=n.parentElement;var ordered=list&&list.tagName.toLowerCase()==='ol';var siblings=list?Array.prototype.slice.call(list.children):[];var number=ordered?(Number(list.getAttribute('start')||1)+Math.max(0,siblings.indexOf(n))):0;var prefix=ordered?number+'. ':'- ';return '\\n'+'  '.repeat(Math.max(0,depth-1))+prefix+children.trim().replace(/\\n/g,'\\n'+'  '.repeat(Math.max(0,depth)));}" +
                "   if(tag==='ul'||tag==='ol')return children+'\\n';" +
                "   if(tag==='p')return children.trim()?'\\n\\n'+children.trim()+'\\n\\n':children;" +
                "   if(tag==='div'||tag==='section'||tag==='article')return children;" +
                "   if(tag==='hr')return '\\n\\n---\\n\\n';" +
                "   return children;" +
                "  }" +
                "  return md(box,0).replace(/\\u00a0/g,' ').replace(/[ \\t]+\\n/g,'\\n').replace(/\\n{3,}/g,'\\n\\n').trim();" +
                " }" +
                " var out=[];var count=0;var total=0;var seen=new Set();" +
                " for(var i=0;i<nodes.length;i++){var role=roleOf(nodes[i]);if(role!=='user'&&role!=='assistant')continue;var identity=nodes[i].getAttribute('data-chatgpt-search-message-ids')||nodes[i].getAttribute('data-turn-key')||nodes[i].getAttribute('data-chatgpt-search-unit-key')||nodes[i].getAttribute('data-content-search-unit-key')||'';if(identity&&seen.has(identity+'|'+role))continue;if(identity)seen.add(identity+'|'+role);var body=clean(nodes[i],role);if(!body)continue;count++;total+=body.length;out.push('['+count+'] '+(role==='assistant'?'助手':'用户')+'（'+role+'，'+body.length+' 字符）\\n'+body);}" +
                " if(!out.length) return 'ERROR: EMPTY_CONVERSATION; selector='+usedSelector+'; matched='+nodes.length;" +
                " var mainText=main.innerText||'';" +
                " var tailNodes=nodes.slice(-8).map(function(n){var role=roleOf(n);var key=n.getAttribute('data-chatgpt-search-unit-key')||n.getAttribute('data-content-search-unit-key')||'';var turn=n.getAttribute('data-turn-key')||'';var id=n.getAttribute('data-message-id')||n.getAttribute('data-chatgpt-search-message-ids')||'';var body=clean(n,role);return {role:role,key:key,turnKey:turn,messageId:id,bodyLength:body.length,bodyPreview:body.slice(0,180)};});" +
                " var diagnostics={url:location.href,title:document.title,mainSource:mainSource,mainRect:(function(){var r=main.getBoundingClientRect();return {width:r.width,height:r.height};})(),mainChildren:main.children.length,conversationRoots:main.querySelectorAll('[data-thread-find-target=\"conversation\"]').length,turnKeyNodes:main.querySelectorAll('[data-turn-key]').length,conversationTurnTestIds:main.querySelectorAll('[data-testid^=\"conversation-turn-\"]').length,chatgptUser:main.querySelectorAll('[data-chatgpt-search-unit-key$=\":user\"]').length,chatgptAssistant:main.querySelectorAll('[data-chatgpt-search-unit-key$=\":assistant\"]').length,contentUser:main.querySelectorAll('[data-content-search-unit-key$=\":user\"]').length,contentAssistant:main.querySelectorAll('[data-content-search-unit-key$=\":assistant\"]').length,legacyUser:main.querySelectorAll('[data-message-author-role=\"user\"]').length,legacyAssistant:main.querySelectorAll('[data-message-author-role=\"assistant\"]').length,assistantMarkdown:main.querySelectorAll('[data-markdown-text-style=\"assistant-message\"]').length,mainTextLength:mainText.length,mainTextTail:mainText.slice(-2200),lastMatchedNodes:tailNodes};" +
                " return '消息数：'+count+'\\n提取字符数：'+total+'\\n识别方式：'+usedSelector+'\\nDOM诊断：'+JSON.stringify(diagnostics)+'\\n\\n'+out.join('\\n\\n'+'='.repeat(72)+'\\n\\n');" +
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

            string startingUrl = await ReadCurrentUrlAsync(token).ConfigureAwait(false);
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
                "  var fb=form.querySelectorAll('button, [role=\\\"button\\\"], input[type=\\\"submit\\\"]');" +
                "  for(var a=fb.length-1;a>=0;a--){var x=fb[a];if(visible(x)){candidates.push(x);if(enabled(x)&&(/send|submit|发送|提交|送出/.test(label(x))||x.type==='submit'||/send-button/.test(label(x)))){send=x;break;}}}" +
                " }" +
                " if(!send && form && typeof form.requestSubmit===\'function\'){form.requestSubmit();return \'OK\';}" +
                " if(!send) {" +
                "  var all=document.querySelectorAll('main button,main [role=\\\"button\\\"],main input[type=\\\"submit\\\"]');" +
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
                string observedUrl = await ReadCurrentUrlAsync(token).ConfigureAwait(false);
                if (!String.Equals(startingUrl, observedUrl, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "CHATGPT_CONVERSATION_CHANGED_DURING_TASK: 已停止等待，避免把其他对话的回复当成本任务结果。");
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
                " var main=document.querySelector('main');" +
                " if(!main) return 'ERROR: MAIN_NOT_FOUND';" +
                // Ignore hidden messages left mounted by ChatGPT's SPA when another chat is opened.
                " function isVisible(el){for(var p=el;p&&p!==document.documentElement;p=p.parentElement){var st=window.getComputedStyle(p);if(st.display==='none'||st.visibility==='hidden'||st.visibility==='collapse'||p.getAttribute('aria-hidden')==='true')return false;}return true;}" +
                " var roots=Array.prototype.slice.call(main.querySelectorAll('[data-thread-find-target=\"conversation\"]')).filter(isVisible);" +
                " var scope=roots.length?roots[roots.length-1]:main;" +
                " var nodes=Array.prototype.slice.call(scope.querySelectorAll('[data-chatgpt-search-unit-key$=\":assistant\"],[data-content-search-unit-key$=\":assistant\"]')).filter(isVisible);" +
                " if(!nodes.length) nodes=Array.prototype.slice.call(scope.querySelectorAll('[data-markdown-text-style=\"assistant-message\"]')).filter(isVisible);" +
                " if(!nodes.length) nodes=Array.prototype.slice.call(scope.querySelectorAll('[data-message-author-role=\"assistant\"]')).filter(isVisible);" +
                " if(!nodes.length && scope!==main) nodes=Array.prototype.slice.call(main.querySelectorAll('[data-chatgpt-search-unit-key$=\\\":assistant\\\"],[data-content-search-unit-key$=\\\":assistant\\\"],[data-markdown-text-style=\\\"assistant-message\\\"],[data-message-author-role=\\\"assistant\\\"]')).filter(isVisible);" +
                " if(!nodes.length) {" +
                "  var diag={mainChildren:main.children.length,conversationRoots:main.querySelectorAll('[data-thread-find-target=\"conversation\"]').length,turnKeys:main.querySelectorAll('[data-turn-key]').length,chatgptAssistant:main.querySelectorAll('[data-chatgpt-search-unit-key$=\":assistant\"]').length,contentAssistant:main.querySelectorAll('[data-content-search-unit-key$=\":assistant\"]').length,assistantMarkdown:main.querySelectorAll('[data-markdown-text-style=\"assistant-message\"]').length,legacyAssistant:main.querySelectorAll('[data-message-author-role=\"assistant\"]').length,mainTextLength:(main.innerText||'').length,mainStart:(main.innerText||'').slice(0,500)};" +
                "  return 'ERROR: ASSISTANT_MESSAGE_NOT_FOUND '+JSON.stringify(diag);" +
                " }" +
                " var node=nodes[nodes.length-1];" +
                " var box=node.matches('[data-markdown-text-style=\"assistant-message\"]')?node:(node.querySelector('[data-markdown-text-style=\"assistant-message\"]')||node.querySelector('[data-response-body]')||node);" +
                " box=box.cloneNode(true);" +
                " box.querySelectorAll('button,svg,textarea,input,[contenteditable=\"true\"],[role=\"textbox\"],[aria-hidden=\"true\"],script,style').forEach(function(e){e.remove();});" +
                " function md(node) {" +
                "  if(node.nodeType===3) return node.nodeValue.replace(/\\u00a0/g,' ');" +
                "  if(node.nodeType!==1) return '';" +
                "  var tag=node.tagName.toLowerCase();" +
                "  if(tag==='br') return '\\n';" +
                "  if(tag==='pre') {var code=node.querySelector('code');var src=code?code.textContent:node.textContent;var cls=code?String(code.className||''):'';var m=cls.match(/language-([a-zA-Z0-9_+#.-]+)/);var tick=String.fromCharCode(96).repeat(3);return '\\n\\n'+tick+(m?m[1]:'')+'\\n'+src.replace(/\\s+$/,'')+'\\n'+tick+'\\n\\n';}" +
                "  if(tag==='table'){var rows=Array.prototype.slice.call(node.querySelectorAll('tr'));var matrix=rows.map(function(r){return Array.prototype.slice.call(r.children).filter(function(c){return c.tagName==='TH'||c.tagName==='TD';}).map(function(c){return (c.innerText||c.textContent||'').replace(/\\s+/g,' ').trim().replace(/\\|/g,'\\\\|');});}).filter(function(r){return r.length;});if(!matrix.length)return '';var width=Math.max.apply(null,matrix.map(function(r){return r.length;}));matrix=matrix.map(function(r){while(r.length<width)r.push('');return r;});var rowText=function(r){return '| '+r.join(' | ')+' |';};var separator='| '+matrix[0].map(function(){return '---';}).join(' | ')+' |';return '\\n\\n'+rowText(matrix[0])+'\\n'+separator+(matrix.length>1?'\\n'+matrix.slice(1).map(rowText).join('\\n'):'')+'\\n\\n';}" +
                "  var inner='';for(var j=0;j<node.childNodes.length;j++)inner+=md(node.childNodes[j]);" +
                "  if(/^h[1-6]$/.test(tag))return '\\n\\n'+'#'.repeat(Number(tag.substring(1)))+' '+inner.trim()+'\\n\\n';" +
                "  if(tag==='strong'||tag==='b')return '**'+inner+'**';" +
                "  if(tag==='em'||tag==='i')return '*'+inner+'*';" +
                "  if(tag==='code')return String.fromCharCode(96)+inner.replace(/\\n/g,' ')+String.fromCharCode(96);" +
                "  if(tag==='p'||tag==='div')return inner.trim()?'\\n\\n'+inner.trim()+'\\n\\n':inner;" +
                "  if(tag==='li')return '\\n- '+inner.trim();" +
                "  if(tag==='ul'||tag==='ol')return '\\n'+inner+'\\n';" +
                "  if(tag==='blockquote')return '\\n\\n'+inner.trim().split('\\n').map(function(x){return '> '+x;}).join('\\n')+'\\n\\n';" +
                "  if(tag==='a'){var href=node.getAttribute('href');return href?'['+inner+']('+href+')':inner;}" +
                "  return inner;" +
                " }" +
                " var text=md(box).replace(/\\u00a0/g,' ').replace(/[ \\t]+\\n/g,'\\n').replace(/\\n{3,}/g,'\\n\\n').trim();" +
                " if(!text) return 'ERROR: EMPTY_ASSISTANT_CONTENT';" +
                " return text;" +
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