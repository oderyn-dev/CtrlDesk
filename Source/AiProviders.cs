using System;
using System.Collections.Generic;
using System.Linq;

namespace WorkCalendar
{
    internal static class AiProviders
    {
        internal static readonly QueryMode[] Choices = { QueryMode.Claude, QueryMode.GPT, QueryMode.Gemini, QueryMode.Ollama };

        internal static string Destination(QueryMode mode)
        {
            switch(mode)
            {
                case QueryMode.Claude: return "Anthropic";
                case QueryMode.GPT: return "OpenAI";
                case QueryMode.Gemini: return "Google Gemini API";
                case QueryMode.Ollama: return "Ollama · localhost";
                default: return "Google 검색";
            }
        }

        internal static string Key(AiOptions options, QueryMode mode)
        {
            switch(mode)
            {
                case QueryMode.Claude: return options.ClaudeKey;
                case QueryMode.GPT: return options.OpenAIKey;
                case QueryMode.Gemini: return options.GeminiKey;
                default: return null;
            }
        }

        internal static string Endpoint(QueryMode mode, string model)
        {
            switch(mode)
            {
                case QueryMode.Claude: return "https://api.anthropic.com/v1/messages";
                case QueryMode.GPT: return "https://api.openai.com/v1/responses";
                case QueryMode.Ollama: return "http://127.0.0.1:11434/api/chat";
                case QueryMode.Gemini:
                    var id=(model??"").Trim();
                    if(id.StartsWith("models/",StringComparison.Ordinal)) id=id.Substring(7);
                    if(id.Length==0 || id.Length>180 || id.Any(ch=>!(Char.IsLetterOrDigit(ch) || ch=='-' || ch=='_' || ch=='.')) || id=="." || id=="..")
                        throw new PlannerInputException("Gemini 모델 ID를 확인하세요.");
                    return "https://generativelanguage.googleapis.com/v1beta/models/"+Uri.EscapeDataString(id)+":generateContent";
                default: throw new PlannerInputException("질문을 보낼 AI를 선택하세요.");
            }
        }

        internal static string Body(QueryMode mode,string model,string system,IList<ChatTurn> turns)
        {
            var body=new Dictionary<string,object>();
            if(mode==QueryMode.GPT)
            {
                body["model"]=model.Trim(); body["store"]=false;
                body["input"]=turns.Select(t=>new {role=t.Role,content=t.Text}).ToArray();
                if(!String.IsNullOrWhiteSpace(system)) body["instructions"]=system;
            }
            else
            {
                body["contents"]=turns.Select(t=>new {role=t.Role=="assistant"?"model":"user",parts=new[]{new {text=t.Text}}}).ToArray();
                if(!String.IsNullOrWhiteSpace(system)) body["systemInstruction"]=new {parts=new[]{new {text=system}}};
            }
            return CloudJson.Write(body);
        }

        private sealed class Part
        {
            public string type {get;set;} public string text {get;set;} public string refusal {get;set;} public bool thought {get;set;}
        }
        private sealed class Item
        {
            public string type {get;set;} public Part[] content {get;set;}
        }
        private sealed class GptResponse { public string status {get;set;} public Item[] output {get;set;} }
        private sealed class GeminiContent {public Part[] parts {get;set;}}
        private sealed class Candidate {public GeminiContent content {get;set;} public string finishReason {get;set;}}
        private sealed class GeminiResponse {public Candidate[] candidates {get;set;}}
        internal static ChatReply Parse(QueryMode mode,string json)
        {
            IEnumerable<string> parts; bool cut;
            if(mode==QueryMode.GPT)
            {
                var response=CloudJson.Read<GptResponse>(json);
                if(response==null || response.status=="failed" || response.status=="cancelled")
                    throw new PlannerInputException("OpenAI가 답변을 완료하지 못했습니다.");
                var output=(response.output??new Item[0]).Where(x=>x!=null && x.type=="message" && x.content!=null)
                    .SelectMany(x=>x.content).Where(x=>x!=null);
                parts=output.Select(x=>x.type=="output_text"?x.text:x.type=="refusal"?x.refusal:null);
                cut=response.status=="incomplete";
            }
            else
            {
                var response=CloudJson.Read<GeminiResponse>(json);
                var answer=response==null || response.candidates==null?null:response.candidates.FirstOrDefault();
                if(answer==null || answer.content==null || answer.content.parts==null)
                    throw new PlannerInputException("Gemini가 텍스트 답변을 제공하지 않았습니다.");
                parts=answer.content.parts.Where(x=>x!=null && !x.thought).Select(x=>x.text);
                cut=answer.finishReason=="MAX_TOKENS";
            }
            var text=String.Join("\n",parts.Where(x=>!String.IsNullOrWhiteSpace(x))).Trim();
            if(text.Length==0)throw new PlannerInputException("텍스트 답변을 받지 못했습니다.");
            return new ChatReply {Text=text,Truncated=cut};
        }
    }
}
