using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WorkCalendar
{
    internal enum QueryMode { Google, Claude, Ollama, GPT, Gemini }
    public sealed class AiOptions
    {
        public string ClaudeKey { get; set; }
        public string Workspace { get; set; }
        public string ClaudeModel { get; set; }
        public string LocalModel { get; set; }
        public string OpenAIKey { get; set; }
        public string OpenAIModel { get; set; }
        public string GeminiKey { get; set; }
        public string GeminiModel { get; set; }
        public string PreferredService { get; set; }
        public bool SkipOpenAIPreview { get; set; }
        public bool SkipGeminiPreview { get; set; }
        public bool SkipOllamaPreview { get; set; }
        public bool ModelChosen { get; set; }
        // After the first confirmed send the person can skip the preview; each sent message still shows what went out.
        public bool SendWithoutPreview { get; set; }
        internal const string DefaultModel = "claude-opus-5-5";
        internal const string PreviousDefault = "claude-haiku-5-5";
        internal static readonly string[] SuggestedModels = { "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5" };
        public AiOptions() { ClaudeModel = DefaultModel; OpenAIModel = "gpt-6.2-sol"; GeminiModel = "gemini-4-neon"; }
        internal string Model(QueryMode mode)
        {
            switch(mode) { case QueryMode.Claude: return ClaudeModel; case QueryMode.GPT: return OpenAIModel;
                case QueryMode.Gemini: return GeminiModel; case QueryMode.Ollama: return LocalModel; default: return null; }
        }
        internal bool SkipPreview(QueryMode mode)
        {
            switch (mode)
            {
                case QueryMode.Claude: return SendWithoutPreview;
                case QueryMode.GPT: return SkipOpenAIPreview;
                case QueryMode.Gemini: return SkipGeminiPreview;
                case QueryMode.Ollama: return SkipOllamaPreview;
                default: return false;
            }
        }
        internal void SetSkipPreview(QueryMode mode, bool skip)
        {
            if(mode==QueryMode.Claude) SendWithoutPreview=skip;
            else if(mode==QueryMode.GPT) SkipOpenAIPreview=skip;
            else if(mode==QueryMode.Gemini) SkipGeminiPreview=skip;
            else if(mode==QueryMode.Ollama) SkipOllamaPreview=skip;
        }
        internal AiOptions Copy() { return (AiOptions)MemberwiseClone(); }
    }

    internal sealed class ChatTurn
    {
        internal string Role;
        internal string Text;
        internal string Display;
    }

    internal sealed class ChatReply
    {
        internal string Text;
        internal bool Truncated;
    }

    internal sealed class AiAssistant : IDisposable
    {
        private sealed class Block { public string type { get; set; } public string text { get; set; } }
        private sealed class Message { public string content { get; set; } }
        private sealed class Reply { public Block[] content { get; set; } public Message message { get; set; } public string stop_reason { get; set; } public bool done { get; set; } public string done_reason { get; set; } }
        private sealed class Model
        {
            public string name { get; set; }
            public string remote_model { get; set; }
            public string remote_host { get; set; }
        }
        private sealed class Inventory { public Model[] models { get; set; } }
        private readonly string path;
        private readonly HttpClient remote, local;
        private Model[] ollamaModels = new Model[0];
        private AiSettingsWindow settings;
        private AiAnswerWindow answer;
        internal AiOptions Options { get; private set; }
        internal PlannerStore Planner { get; set; }
        internal CloudLibrary Calendars { get; set; }
        internal QueryMode Mode { get; private set; }
        internal event EventHandler ModeChanged;
        internal string SettingsProblem { get; private set; }

        internal AiAssistant(string path, HttpMessageHandler remoteHandler = null, HttpMessageHandler localHandler = null)
        {
            this.path = path;
            remote = new HttpClient(remoteHandler ?? new HttpClientHandler { AllowAutoRedirect = false });
            local = new HttpClient(localHandler ?? new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
            remote.Timeout = local.Timeout = TimeSpan.FromSeconds(300);
            remote.MaxResponseContentBufferSize = local.MaxResponseContentBufferSize = 2 * 1024 * 1024;
            Options = new AiOptions();
            if (!File.Exists(path)) return;
            try
            {
                var packed = CloudJson.Read<string>(File.ReadAllText(path));
                var clear = ProtectedData.Unprotect(Convert.FromBase64String(packed), null, DataProtectionScope.CurrentUser);
                try { Options = CloudJson.Read<AiOptions>(Encoding.UTF8.GetString(clear)) ?? Options; }
                finally { Array.Clear(clear,0,clear.Length); }
                // Connections saved before the assistant upgrade kept the old default; move them to the current model
                // unless the person picked a model on purpose.
                if (!Options.ModelChosen && (String.IsNullOrWhiteSpace(Options.ClaudeModel) || Options.ClaudeModel == AiOptions.PreviousDefault))
                    Options.ClaudeModel = AiOptions.DefaultModel;
                QueryMode chosen;
                if (Enum.TryParse(Options.PreferredService, out chosen) && Enum.IsDefined(typeof(QueryMode),chosen)) Mode=chosen;
            }
            catch(Exception e)
            {
                if(!(e is IOException || e is UnauthorizedAccessException || e is CryptographicException || e is FormatException ||
                    e is ArgumentException || e is InvalidOperationException)) throw;
                SettingsProblem = "저장된 AI 연결을 읽을 수 없어요. 이 Windows 사용자로 연결을 다시 저장하세요.";
            }
        }

        internal void Save(AiOptions next)
        {
            var bytes = Encoding.UTF8.GetBytes(CloudJson.Write(next));
            try
            {
                var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
                LocalFile.Write(path, Convert.ToBase64String(encrypted));
                Options = next; SettingsProblem = null;
            }
            catch(Exception e)
            {
                if (!(e is CryptographicException || e is IOException || e is UnauthorizedAccessException)) throw;
                throw new PlannerInputException("이 Windows 사용자에게 AI 연결 정보를 저장하지 못했어요.");
            }
            finally { Array.Clear(bytes,0,bytes.Length); }
        }

        internal void Select(QueryMode mode)
        {
            if(mode!=Mode && SettingsProblem==null)
            {
                var saved=Options.Copy(); saved.PreferredService=mode.ToString();
                try { Save(saved); } catch(PlannerInputException) { /* Selection still works for this session. */ }
            }
            Mode = mode; var changed = ModeChanged; if(changed != null)changed(this,EventArgs.Empty);
        }

        internal void OpenSettings() { OpenSettings(Mode); }
        internal void OpenSettings(QueryMode mode)
        {
            if(settings == null)
            {
                settings = new AiSettingsWindow(this, mode);
                settings.Closed += delegate { settings = null; };
                settings.Show();
            }
            else settings.FocusProvider(mode);
            if(settings.WindowState == System.Windows.WindowState.Minimized)settings.WindowState = System.Windows.WindowState.Normal;
            settings.Activate();
        }

        internal void Ask(QueryMode mode, string question)
        {
            if(String.IsNullOrWhiteSpace(question))throw new PlannerInputException("질문을 입력하세요.");
            if(question.Length>12000)throw new PlannerInputException("질문은 12,000자까지 입력하세요.");
            OpenAssistant().Submit(mode, question.Trim());
        }

        internal AiAnswerWindow OpenAssistant()
        {
            if(answer == null)
            {
                answer = new AiAnswerWindow(this, Mode == QueryMode.Google ? QueryMode.Claude : Mode);
                answer.Closed += delegate { answer = null; };
                answer.Show();
            }
            if(answer.WindowState == System.Windows.WindowState.Minimized)answer.WindowState = System.Windows.WindowState.Normal;
            answer.Activate();
            return answer;
        }

        internal bool Ready(QueryMode mode)
        {
            if(String.IsNullOrWhiteSpace(Options.Model(mode)))return false;
            return mode==QueryMode.Ollama || !String.IsNullOrWhiteSpace(AiProviders.Key(Options,mode));
        }

        internal async Task<string[]> InstalledModels(CancellationToken cancel)
        {
            using(var response = await local.GetAsync("http://127.0.0.1:11434/api/tags",cancel))
            {
                if(!response.IsSuccessStatusCode)throw new PlannerInputException("Ollama의 모델 목록을 읽지 못했어요.");
                var list = CloudJson.Read<Inventory>(await response.Content.ReadAsStringAsync());
                ollamaModels = (list == null || list.models == null ? new Model[0] : list.models)
                    .Where(m => m != null && !String.IsNullOrWhiteSpace(m.name)).ToArray();
                return ollamaModels.Select(m => m.name).ToArray();
            }
        }

        internal string OllamaRoute(string model)
        {
            var selected = ollamaModels.FirstOrDefault(m => m.name == model || m.name == model + ":latest");
            if (selected == null) return "처리 위치 미확인";
            if (!String.IsNullOrWhiteSpace(selected.remote_model) || !String.IsNullOrWhiteSpace(selected.remote_host))
                return "원격 실행 모델";
            return "모델 목록에 원격 표시 없음";
        }

        internal string Destination(QueryMode mode)
        {
            return mode == QueryMode.Ollama ? "Ollama · " + OllamaRoute(Options.LocalModel) : AiProviders.Destination(mode);
        }

        internal async Task<string> Query(QueryMode mode, string prompt, CancellationToken cancel)
        {
            var reply = await Chat(mode, null, new[]{ new ChatTurn { Role = "user", Text = prompt } }, false, cancel);
            return reply.Text;
        }

        // Effort and server-side fallbacks only exist on the newer model families; older IDs would reject them.
        internal static bool SupportsEffort(string model)
        {
            var m = (model ?? "").Trim();
            return new[]{"claude-opus-5","claude-sonnet-5","claude-haiku-5","claude-fable-5","claude-mythos-5",
                "claude-opus-4-6","claude-opus-4-7","claude-opus-4-8","claude-sonnet-4-6"}.Any(p => m.StartsWith(p, StringComparison.Ordinal));
        }
        internal static bool SupportsFallback(string model)
        {
            var m = (model ?? "").Trim();
            return m == "claude-opus-5-5" || m == "claude-opus-5" || m == "claude-sonnet-5-5" || m == "claude-fable-5-1" || m == "claude-fable-5-2";
        }

        internal string RequestBody(QueryMode mode, string system, System.Collections.Generic.IList<ChatTurn> turns, bool thorough)
        {
            if(mode==QueryMode.GPT || mode==QueryMode.Gemini) return AiProviders.Body(mode,Options.Model(mode),system,turns);
            var messages = turns.Select(t => new System.Collections.Generic.Dictionary<string,object> { {"role", t.Role}, {"content", t.Text} }).ToList();
            if (mode == QueryMode.Claude)
            {
                var body = new System.Collections.Generic.Dictionary<string,object> {
                    {"model", Options.ClaudeModel.Trim()}, {"max_tokens", 16000}, {"messages", messages} };
                if (!String.IsNullOrWhiteSpace(system)) body["system"] = system;
                if (SupportsEffort(Options.ClaudeModel))
                    body["output_config"] = new System.Collections.Generic.Dictionary<string,object> { {"effort", thorough ? "medium" : "low"} };
                if (SupportsFallback(Options.ClaudeModel)) body["fallbacks"] = "default";
                return CloudJson.Write(body);
            }
            if (!String.IsNullOrWhiteSpace(system))
                messages.Insert(0, new System.Collections.Generic.Dictionary<string,object> { {"role","system"}, {"content",system} });
            return CloudJson.Write(new System.Collections.Generic.Dictionary<string,object> {
                {"model", Options.LocalModel.Trim()}, {"stream", false}, {"messages", messages} });
        }

        internal async Task<ChatReply> Chat(QueryMode mode, string system, System.Collections.Generic.IList<ChatTurn> turns, bool thorough, CancellationToken cancel)
        {
            if(!Ready(mode))throw new PlannerInputException(mode==QueryMode.Ollama ? "Ollama 모델을 먼저 선택하세요." : mode+" API 키와 모델을 먼저 연결하세요.");
            if(turns == null || turns.Count == 0 || turns[turns.Count-1].Role != "user")throw new PlannerInputException("보낼 질문이 없어요.");
            bool claude = mode == QueryMode.Claude;
            var json = RequestBody(mode, system, turns, thorough);
            using(var request = new HttpRequestMessage(HttpMethod.Post,AiProviders.Endpoint(mode,Options.Model(mode))))
            {
                if(claude)
                {
                    request.Headers.Add("x-api-key", Options.ClaudeKey);
                    request.Headers.Add("anthropic-version","2026-10-21");
                    if(SupportsFallback(Options.ClaudeModel))request.Headers.Add("anthropic-beta","server-side-fallback-2026-07-01");
                    if(!String.IsNullOrWhiteSpace(Options.Workspace))request.Headers.Add("anthropic-workspace-id",Options.Workspace);
                }
                else if(mode==QueryMode.GPT)request.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",Options.OpenAIKey);
                else if(mode==QueryMode.Gemini)request.Headers.Add("x-goog-api-key",Options.GeminiKey);
                request.Content = new StringContent(json,Encoding.UTF8,"application/json");
                using(var response = await (mode==QueryMode.Ollama ? local : remote).SendAsync(request,cancel))
                {
                    var code = (int)response.StatusCode;
                    if(code == 401 || code == 403)throw new PlannerInputException("API 키, 워크스페이스 권한 및 모델 접근 권한을 확인하세요.");
                    if(code == 429)throw new PlannerInputException("사용 한도 또는 요청 빈도 제한에 도달했어요. 잠시 뒤 다시 시도하세요.");
                    if(code == 400 || code == 402 || code == 404)throw new PlannerInputException("연결 설정의 모델 이름과 계정의 사용 가능 여부를 확인하세요. (HTTP " + code + ")");
                    if(code == 529 || code >= 500)throw new PlannerInputException("AI 서비스가 잠시 혼잡해요. 잠시 뒤 다시 보내세요. (HTTP " + code + ")");
                    if(!response.IsSuccessStatusCode)throw new PlannerInputException("AI 서비스 응답 오류 (HTTP " + code + ")");
                    var jsonReply=await response.Content.ReadAsStringAsync();
                    if(mode==QueryMode.GPT || mode==QueryMode.Gemini)return AiProviders.Parse(mode,jsonReply);
                    var reply = CloudJson.Read<Reply>(jsonReply);
                    if(claude && reply != null && reply.stop_reason == "refusal")
                        throw new PlannerInputException("Claude가 이 요청에는 답하지 않았어요. 표현을 바꿔 다시 보내세요.");
                    var text = reply == null ? "" : claude && reply.content != null ?
                        String.Join("\n",reply.content.Where(p=>p != null && p.type=="text").Select(p=>p.text)) :
                        !claude && reply.message != null ? reply.message.content : "";
                    if(String.IsNullOrWhiteSpace(text))throw new PlannerInputException("서비스에서 텍스트 답변을 받지 못했어요.");
                    var cut = claude ? reply.stop_reason == "max_tokens" : reply.done_reason == "length";
                    return new ChatReply { Text = text.Trim(), Truncated = cut };
                }
            }
        }
        public void Dispose()
        {
            if(settings != null)settings.Close();
            if(answer != null)answer.Close();
            remote.Dispose(); local.Dispose();
        }
    }
}
