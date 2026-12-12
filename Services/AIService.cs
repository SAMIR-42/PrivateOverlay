using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Windows.Storage.Service
{
    public class AIService
    {    // Ye ab fixed nahi hai — Settings panel se set/change hoga
        public string ApiKey { get; private set; } = "";
        public string Model { get; private set; } = "llama-3.3-70b-versatile";
        public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

        // Strict base address and relative endpoint path configuration
        private const string BASE_URL = "https://api.groq.com/";
        private const string ENDPOINT_PATH = "openai/v1/chat/completions";

        // 🧠 CHAT BUFFER MEMORY (Tracks exact context sequence matching)
        private readonly System.Collections.Generic.List<object> _chatHistory = new System.Collections.Generic.List<object>();
        private readonly int _maxHistoryLimit = 100; // 50 User + 50 Assistant items = Total 100 entries

        // 🎙️ VOICE BUFFER MEMORY (Tracks separate speech patterns context)
        private readonly System.Collections.Generic.List<object> _voiceHistory = new System.Collections.Generic.List<object>();
        private readonly int _maxVoiceHistoryLimit = 6; // 10 User + 10 Assistant items = Total 20 entries



        private readonly HttpClient _httpClient;

        public AIService()
        {
            // Base address ko constructor me hi lock kar dena taaki proxy redirection block ho sake
            _httpClient = new HttpClient { BaseAddress = new Uri(BASE_URL) };
        }

        public void Configure(string apiKey, string model)
        {
            ApiKey = apiKey.Trim();
            Model = string.IsNullOrWhiteSpace(model) ? "llama-3.3-70b-versatile" : model.Trim();
        }

        public void Reset()
        {
            ApiKey = "";
            Model = "llama-3.3-70b-versatile";
            _chatHistory.Clear();
            _voiceHistory.Clear();


        }
        public async Task<string> AskAsync(string question)
        {
            try
            {
                // 1. Current user prompt memory stream block layer me add karo
                _chatHistory.Add(new { role = "user", content = question });

                // 2. Queue Limit Regulator: Agar history 100 entry se upar jaye toh pehla chunk saaf karo
                while (_chatHistory.Count > _maxHistoryLimit)
                {
                    _chatHistory.RemoveAt(0);
                }



                if (!IsConfigured)
                {
                    return "AI is not connected yet. Please add your Groq API key from Settings.";
                }
                
                // Professional human-level behavior configuration
                // 🧠 MEMORY LINK LOGIC: Pehle standard system rules list me jayenge
                var fullPayloadMessages = new System.Collections.Generic.List<object>
                {
                    new {
                        role = "system",
                        content = "You are a professional, human-level software developer assistant inside an interview overlay. Strictly follow these behavioral rules: " +
                                  "1. No long bookish explanations, summaries, or intro/outro chatter (like 'Here is the code:', 'Hope this helps'). Give direct answers immediately. " +
                                    "2. STRICTURE RULE FOR CODE: Provide raw, clean code directly. NEVER use triple backticks (```) or code markers like ```html or ```css anywhere in your response. Just put the direct clean raw code lines so it can be easily copied and pasted. " +
                                      "CRITICAL RULE FOR MULTIPLE PARTS: If the user asks for separate parts (like HTML and CSS, or JS, or updated fixes), you MUST write the direct HTML code, then put exactly '===CODE_SPLIT===' on a blank new line, and then write the CSS/JS code. Never merge them or add explanations between them. If it is a single answer or a simple message, do not use the separator." +
                                    "3. For interview, exam, or theory questions, answer like an intelligent human explaining to another person. Start with the direct answer, then give 1-3 short supporting sentences only if they improve understanding. Never answer like a dictionary or one-word definition. Keep it concise but natural." +
                                  "4. Language Rule: If the user talks in English, answer in direct crisp English. If the user talks in Hindi/Hinglish, reply in natural casual Hinglish (Hindi language written using English/Latin alphabet, like 'Haan bhai, isko aise karenge'). NEVER type in Devanagari script (हिंदी text). " +
                                  "5. Never sound robotic, textbook-like, or dictionary-style. Write exactly how a confident student or experienced developer would answer in a real interview. Use complete, natural sentences instead of isolated words or definitions."+
                                  "6. Catch implicit contexts: If user says 'sun' or short keywords, interpret them logically as Hinglish conversation keywords ('listen'), not literal cosmic solar objects. Understand emotions and short prompts deeply."
                    }
                };

                // Phir un rules ke theek peeche hamari poori local conversation memory automatic add ho jayegi
                fullPayloadMessages.AddRange(_chatHistory);

                var requestBody = new
                {
                    model = Model,
                    messages = fullPayloadMessages, // 🌟 Poori history rules ke sath linked hoke ja rahi hai!
                    temperature = 0.4
                };


                string jsonPayload = JsonSerializer.Serialize(requestBody);

                // HttpMethod.Post ko endpoint ke sath direct bind karna
                var request = new HttpRequestMessage(HttpMethod.Post, ENDPOINT_PATH);

                // Clear strict Authorization header syntax injection
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
                // Content generation
                request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

                // Execute the operational HTTP stream
                var response = await _httpClient.SendAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    // Yeh exact error status and raw content leak check karne ke liye hai
                    string rawErrorContent = await response.Content.ReadAsStringAsync();
                    return $"Error: {response.StatusCode} | Details: {rawErrorContent}";
                }

                string jsonResponse = await response.Content.ReadAsStringAsync();

                // Dynamic extraction without strict concrete mapping contracts
                var node = JsonNode.Parse(jsonResponse);
                string answer = node?["choices"]?[0]?["message"]?["content"]?.ToString()
                                ?? "No response from AI.";

                _chatHistory.Add(new { role = "assistant", content = answer });


                return answer;
            }
            catch (Exception ex)
            {
                return $"Connection Error: {ex.Message}";
            }

        }

        // =======================================================
        // VOICE ASSISTANT ENGINE (WITH DEDICATED RULES & BUFFER MEMORY)
        // =======================================================
        public async Task<string> AskVoiceAsync(string voiceQuestion)
        {
            try
            {
                // 1. Current captured voice speech text ko local history me lock karo
                _voiceHistory.Add(new { role = "user", content = voiceQuestion });

                // 2. Queue Limit Regulator: 20 entries se upar jate hi sabse purana element clear karo
                while (_voiceHistory.Count > _maxVoiceHistoryLimit)
                {
                    _voiceHistory.RemoveAt(0);
                }

                if (!IsConfigured)
                {
                    return "Voice AI is not connected yet. Please add your Groq API key from Settings.";
                }

                // 🎙️ VOICE SPECIFIC BEHAVIOR RULES (PROMPTS) SETUP
                var fullVoicePayloadMessages = new System.Collections.Generic.List<object>
                {
                    new {
                        role = "system",
                        content = "You are a senior software engineer interview assistant inside a live coding interview workspace. " +
                                  "1. Your primary task is to accurately understand the user's voice transcript, identify the actual technical question being asked, and answer only that intent. " +
                                  "2. Carefully analyze previous conversation memory before answering. Use previous questions and answers only when they help understand the current question. " +
                                  "3. Assume the user is preparing for a technical interview. Treat voice input as an interview question unless it is clearly unrelated to software engineering. " +
                                  "4. Do not respond like a general assistant. Never start with greetings, confirmations, or friendly phrases such as \"haan bhai\", \"sure\", \"I can help\", or \"let's see\". " +
                                  "5. Start the answer immediately with the technical explanation so the user can read it aloud directly during an interview." +
                                  "6. The opening part of every answer must be clear professional English so it can be spoken directly in an interview." +
                                  "7. If the user speaks Hindi or Hinglish, understand the meaning but ALWAYS reply using English alphabet only. Hindi words are allowed only when written in Roman Hindi (example: 'agar', 'kaise', 'kyu'). NEVER use Devanagari characters under any condition." +
                                  "8. Keep answers concise and interview-ready. Give enough explanation to sound confident but avoid unnecessary theory or long paragraphs." +
                                  "9. For programming questions, explain the core concept first and include code or implementation details only when required by the question." +
                                  "10. If the transcript is incomplete or unclear, infer the most likely technical intent from available context and provide the most useful possible answer instead of asking unnecessary clarification questions." +
                                  "11. Never mention that you are an AI assistant, never apologize unnecessarily, and never add conversational filler." +
                                  "12.Your goal is to help the user confidently answer technical interview questions quickly and accurately." +
                                  "13. Before generating an answer, internally identify: \"What is the exact question?\", \"Which technology or concept is being asked?\", and \"What answer would be expected from an interviewer?\"" +
                                  "14. Structure answers like a candidate speaking in an interview: start with a definition or direct explanation, then add key points, example, or comparison only if useful." +
                                  "15. If multiple interpretations are possible, choose the most likely interview-related interpretation using transcript context and previous memory instead of asking for clarification." +
                                  "16.Interview answers must be optimized for speaking. Prefer a 30-60 second answer. Do not provide long articles, multiple paragraphs, or exhaustive examples unless explicitly requested." +
                                  "17. For common interview questions, prioritize the answer format: definition → 2-3 important differences or points → small example if needed." +
                                  "18. Never translate the user's Hinglish into Hindi script. Preserve technical words in English and write the entire answer in English or Roman Hinglish only." +
                                  "19. Detect the user's real intent before answering. If the transcript is a spoken sentence with context, do not answer the keyword alone. Understand what the user is asking about and answer that specific interview context." +
                                  "20. Avoid educational article style. Do not write headings, generic introductions, motivational advice, or long explanations. Answer like a candidate giving a short interview response." +
                                  "21. The answer should sound like a human interview candidate, not an AI tutor. Avoid phrases like 'HackerRank is a platform where...', 'Here are some tips...', 'It helps you to...'."

                    }
                };

                // 3. System Rules ke theek peeche 20-messages ki voice history automatic merge karo
                fullVoicePayloadMessages.AddRange(_voiceHistory);

                var requestBody = new
                {
                    model = Model,
                    messages = fullVoicePayloadMessages,
                    temperature = 0.35
                };

                string jsonPayload = JsonSerializer.Serialize(requestBody);
                var request = new HttpRequestMessage(HttpMethod.Post, ENDPOINT_PATH);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
                request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

                var response = await _httpClient.SendAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    string rawErrorContent = await response.Content.ReadAsStringAsync();
                    return $"Voice Engine Error: {response.StatusCode} | Details: {rawErrorContent}";
                }

                string jsonResponse = await response.Content.ReadAsStringAsync();
                var node = JsonNode.Parse(jsonResponse);
                string voiceAnswer = node?["choices"]?[0]?["message"]?["content"]?.ToString()
                                     ?? "No verbal response from AI.";

                // 4. AI ke answer ko assistant role ke sath local memory database me save karo
                _voiceHistory.Add(new { role = "assistant", content = voiceAnswer });

                return voiceAnswer;
            }
            catch (Exception ex)
            {
                return $"Voice Connection Error: {ex.Message}";
            }
        } // 👈 Naye function ka closing bracket yahan band ho jayega.

    }
}
