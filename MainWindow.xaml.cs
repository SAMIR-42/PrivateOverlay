using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading.Tasks;

using System.IO;
using System.Windows.Media.Imaging;

using WpfButton = System.Windows.Controls.Button;
using WpfStackPanel = System.Windows.Controls.StackPanel;
using WpfTextBlock = System.Windows.Controls.TextBlock;
using WpfGrid = System.Windows.Controls.Grid;
using WpfBorder = System.Windows.Controls.Border;

using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfThickness = System.Windows.Thickness;
using WpfFontWeights = System.Windows.FontWeights;
using WpfTextWrapping = System.Windows.TextWrapping;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Brushes = System.Windows.Media.Brushes;


using Color = System.Windows.Media.Color;

namespace Windows.Storage.Service
{
    public partial class MainWindow : Window
    {
        private readonly AIService _aiService = new AIService();
        private readonly AudioRecorderService _audioService = new AudioRecorderService();

        private readonly MobileBridgeService _mobileBridgeService = new MobileBridgeService();
        private readonly List<MobileMessage> _phoneMessages = new();

        private const int HOTKEY_ID = 9000;

        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint VK_O = 0x4F;

        private const int WM_HOTKEY = 0x0312;


        // --- AUTOMATED CHAT DETECTOR STRIP ---
        private const int HOTKEY_START_ID = 9501;
        private const int HOTKEY_STOP_ID = 9502;
        private const uint VK_Q = 0x51; // Q Key
        private const uint VK_W = 0x57; // W Key

        private bool _isClipboardDetectionActive = false;
        private string _lastProcessedText = string.Empty;






        // --- UPDATED SECURITY FLAGS ---

        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011; // Windows 10/11 standard capture exclusion


        private readonly List<ConversationItem> _conversations = new();

        private readonly List<ConversationItem> _voiceConversations = new();


        private HwndSource? _source;

        // section navigation state
        private UIElement? _activeSection;
        private WpfButton? _activeNavButton;

        // voice section state
        private bool _isListening;

        // Live deepgram words track karne ke liye variable
        private string _liveVoiceBuffer = string.Empty;


        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(
            IntPtr hWnd,
            int id,
            uint fsModifiers,
            uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(
            IntPtr hWnd,
            int id);

        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(
            IntPtr hWnd,
            uint dwAffinity);

        public MainWindow()
        {
            InitializeComponent();

            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                    Hide();
            };

            SourceInitialized += MainWindow_SourceInitialized;
            Closed += MainWindow_Closed;



            _activeSection = ChatSection;
            _activeNavButton = NavChatButton;

            _audioService.OnTranscriptReceived += (liveText) =>
            {
                Dispatcher.Invoke(() =>
                {
                    // Saare live text ko background variable me bina kate save karo
                    _liveVoiceBuffer = liveText;

                    // 🌟 LIVE FULL TEXT STREAM: Koi dot-dot nahi lagega, poora sawal live dikhega!
                    VoiceStatusText.Text = "Listening: " + liveText;
                });
            };


            // --- UPDATED SMART MOBILE GATEWAY ROTATION ---
            _mobileBridgeService.OnMessageReceived += (msg) =>
            {
                Dispatcher.Invoke(() =>
                {
                    // Agar mobile ne automatic voice container bypass trigger kiya hai
                    if (msg.Type == "voice_text" || (msg.TextContent != null && msg.TextContent.StartsWith("[VOICE]")))
                    {
                        // Raw tag strip clean-up loop
                        string cleanMobileQuery = msg.TextContent.Replace("[VOICE]", "").Trim();

                        if (!string.IsNullOrWhiteSpace(cleanMobileQuery))
                        {
                            // Core Background Pipeline Automation Trigger
                            ProcessMobileToVoicePipeline(cleanMobileQuery);
                        }
                    }
                    else
                    {
                        // EXISTING LOGIC UNTOUCHED: Normal text, photo, and files will go to workspace row 3
                        AddPhoneMessage(msg);
                    }
                });
            };


            // 🚀 AUTOMATED INITIALIZATION & ACCENT ROUTING
            this.Loaded += (s, e) =>
            {
                LoadSavedSettings();

                // 🌟 FIX: Yeh line missing thi! Server socket ko listen mode me start karo.
                _mobileBridgeService.Start();

                // Network address dynamically compute karke textbox me show karna
                PhoneBridgeUrlText.Text = _mobileBridgeService.GetLocalUrl();

                // 🚀 DYNAMIC VOICE ASSISTANT INSTRUCTION LINK BYPASS
                DynamicVoiceUrlText.Text = _mobileBridgeService.GetLocalUrl();


                // Overlay khulte hi directly input focus lock karna
                PromptBox.Focus();
                Keyboard.Focus(PromptBox);

                // Har baar jab Windows Clipboard badlega, yeh trigger hoga (Built-in WPF framework level event)
                ClipboardNotificationLoop();

            };



        }


        // --- NAYI SOLID WIN32 APIs ACCENT POLICY KE LIYE ---
        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        private enum AccentState
        {
            ACCENT_DISABLED = 0,
            ACCENT_ENABLE_GRADIENT = 1,
            ACCENT_ENABLE_TRANSPARENTBACKGROUND = 2, // OS level pure transparency
            ACCENT_ENABLE_BLURBEHIND = 3,
            ACCENT_ENABLE_ACRYLICBLURBEHIND = 4
        }

        private struct AccentPolicy
        {
            public AccentState AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }





        private void MainWindow_SourceInitialized(
     object? sender,
     EventArgs e)
        {
            // 1. Direct window native handle extract karna
            IntPtr windowHandle = new WindowInteropHelper(this).Handle;

            _source = (HwndSource)PresentationSource.FromVisual(this)!;
            _source.AddHook(HwndHook);

            RegisterHotKey(
                windowHandle,
                HOTKEY_ID,
                MOD_CONTROL | MOD_SHIFT,
                VK_O);

            // Nayi hotkeys background me chalu-band karne ke liye
            RegisterHotKey(windowHandle, HOTKEY_START_ID, MOD_CONTROL | MOD_SHIFT, VK_Q);
            RegisterHotKey(windowHandle, HOTKEY_STOP_ID, MOD_CONTROL | MOD_SHIFT, VK_W);


            // --- CRUCIAL OVERRULE FIX ---

            // Step A: Window ko strict protection mode me lock karna (0x11)
            SetWindowDisplayAffinity(windowHandle, WDA_EXCLUDEFROMCAPTURE);

            // Step B: SetWindowCompositionAttribute (Jo pehle likha tha)
            var accent = new AccentPolicy { AccentState = AccentState.ACCENT_ENABLE_TRANSPARENTBACKGROUND };
            int accentStructSize = Marshal.SizeOf(accent);
            IntPtr accentPtr = Marshal.AllocHGlobal(accentStructSize);
            Marshal.StructureToPtr(accent, accentPtr, false);

            var data = new WindowCompositionAttributeData
            {
                Attribute = 19, // WCA_ACCENT_POLICY
                Data = accentPtr,
                SizeOfData = accentStructSize
            };

            SetWindowCompositionAttribute(windowHandle, ref data);
            Marshal.FreeHGlobal(accentPtr);

            // Step C: Chromium Engine Bypass Hook
            // Google Meet aur Chrome ke display stream engine ko completely confuse karne ke liye
            // Hum is handle ko process tracking se alag se system affinity me force inject kar dete hain.
            try
            {
                IntPtr mainProcHandle = Process.GetCurrentProcess().MainWindowHandle;
                if (mainProcHandle != IntPtr.Zero && mainProcHandle != windowHandle)
                {
                    SetWindowDisplayAffinity(mainProcHandle, WDA_EXCLUDEFROMCAPTURE);
                }
            }
            catch { }
        }


        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int hotkeyId = wParam.ToInt32();

                if (hotkeyId == HOTKEY_ID)
                {
                    ToggleOverlay();
                    handled = true;
                }
                // Case 1: USER NE CTRL + SHIFT + Q DABAYA (CHALU KARO)
                else if (hotkeyId == HOTKEY_START_ID)
                {
                    _isClipboardDetectionActive = true;
                    StatusText.Text = " Silent Chat Loop: ON"; // UI Status badlega
                                                               // Jaise hi chalu ho, pehle se clipboard me padi cheez ko ignore karne ke liye flush karo
                    if (Clipboard.ContainsText()) { _lastProcessedText = Clipboard.GetText(); }
                    handled = true;
                }
                // Case 2: USER NE CTRL + SHIFT + W DABAYA (BAND KARO)
                else if (hotkeyId == HOTKEY_STOP_ID)
                {
                    _isClipboardDetectionActive = false;
                    StatusText.Text = " With you"; // Normal Status back
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }


        private void ToggleOverlay()
        {
            // Agar window samne khuli hui hai aur minimized nahi hai, toh use minimize kar do
            if (IsVisible && WindowState != WindowState.Minimized)
            {
                WindowState = WindowState.Minimized;
            }
            else
            {
                // Agar window minimized hai ya piche chhupi hai, toh use wapas screen par restore karo
                Show();
                WindowState = WindowState.Normal;
                Activate();

                // Naye loop timing ke sath affinity ko hamesha ke liye lock rakhna
                IntPtr windowHandle = new WindowInteropHelper(this).Handle;
                if (windowHandle != IntPtr.Zero)
                {
                    SetWindowDisplayAffinity(windowHandle, WDA_EXCLUDEFROMCAPTURE);
                }

                // 🌟 NAYA LOGIC: Hotkey se app khulne par bina mouse touch kiye direct type karo!
                PromptBox.Focus();
                Keyboard.Focus(PromptBox);
            }
        }



        // TITLE BAR DRAG
        private void TitleBar_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        // SECTION NAVIGATION
        private void NavButton_Click(
     object sender,
     RoutedEventArgs e)
        {
            if (sender is not WpfButton clicked)
                return;

            UIElement target = clicked.Name switch
            {
                nameof(NavVoiceButton) => VoiceSection,
                nameof(NavCodeButton) => CodeSection,
                _ => ChatSection
            };

            ShowSection(target, clicked);
        }


        private void ShowSection(
            UIElement target,
            WpfButton navButton)
        {
            if (_activeSection == target)
                return;

            if (_activeSection != null)
                _activeSection.Visibility = Visibility.Collapsed;

            if (_activeNavButton != null)
                _activeNavButton.Tag = null;

            target.Visibility = Visibility.Visible;

            var fadeIn = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromSeconds(0.22),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            target.BeginAnimation(UIElement.OpacityProperty, fadeIn);

            navButton.Tag = "active";

            _activeSection = target;
            _activeNavButton = navButton;

            // 🌟 NAYA LOGIC: Agar user wapas Chat section par aaya hai, toh focus box me lock kar do
            if (target == ChatSection)
            {
                PromptBox.Focus();
                Keyboard.Focus(PromptBox);
            }
        }

        // CHAT · SEND
        private void SendButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            SendQuestion();
        }

        private void PromptBox_KeyDown(
        object sender,
        System.Windows.Input.KeyEventArgs e)
        {
            // Case A: Agar user ne SHIFT + ENTER ek sath dabaya hai, toh new line aani chahiye
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                // Key event ko yahi handle kar dena taaki text box native return crash na kare
                e.Handled = true;

                int caretIndex = PromptBox.CaretIndex;

                // Text ke andar current cursor position par safely naya line break inject karna
                PromptBox.Text = PromptBox.Text.Insert(caretIndex, Environment.NewLine);

                // Cursor position ko naye line ke aage shift kar dena smoothness ke liye
                PromptBox.CaretIndex = caretIndex + Environment.NewLine.Length;
            }
            // Case B: Agar user ne sirf single ENTER dabaya hai, toh direct instant message send hona chahiye
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true; // Windows ka default sound and layout line break block karna
                SendQuestion();   // Core Groq integration function ko hit karna
            }
        }


        private async void SendQuestion()
        {
            string question = PromptBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(question))
                return;

            PromptBox.Clear();
            PromptBox.Focus();

            string answer = await _aiService.AskAsync(question);

            if (answer.Contains("===CODE_SPLIT==="))
            {
                string[] codeParts = answer.Split(new[] { "===CODE_SPLIT===" }, StringSplitOptions.RemoveEmptyEntries);

                for (int i = 0; i < codeParts.Length; i++)
                {
                    string cleanPart = codeParts[i].Trim();
                    if (!string.IsNullOrWhiteSpace(cleanPart))
                    {
                        // BADLO: Agar pehla part hai toh real question bhejo, baaki parts ke liye empty string "" pass karo
                        AddConversation(i == 0 ? question : "", cleanPart);
                    }
                }
            }
            else
            {
                AddConversation(question, answer);
            }

            ConversationScrollViewer.ScrollToEnd();
        }



        // CHAT · CONVERSATION (5-item rolling window — unchanged logic)
        // --- UPDATED UNIVERSAL HISTORY ENGINE ---
        private void AddConversation(string question, string answer, bool isVoiceCall = false)
        {
            var conversation = new ConversationItem
            {
                Question = question,
                Answer = answer
            };

            if (isVoiceCall)
            {
                // Voice thread ki history manage karo (Max 5)
                _voiceConversations.Add(conversation);
                if (_voiceConversations.Count > 5)
                {
                    _voiceConversations.RemoveAt(0);
                    if (VoiceConversationStack.Children.Count >= 1)
                        VoiceConversationStack.Children.RemoveAt(0);
                }

                // Card create karke Voice stack me bhej do
                CreateConversationCard(conversation, true);
            }
            else
            {
                // Normal chat thread ki history manage karo (Max 5)
                _conversations.Add(conversation);
                if (_conversations.Count > 5)
                {
                    _conversations.RemoveAt(0);
                    if (ConversationStack.Children.Count >= 1)
                        ConversationStack.Children.RemoveAt(0);
                }

                // Card create karke main chat stack me bhej do
                CreateConversationCard(conversation, false);
            }
        }


        // --- UPDATED SMART ROUTING CARD DESIGNER ---
        private void CreateConversationCard(ConversationItem conversation, bool isVoiceCall = false)
        {
            var container = new WpfStackPanel
            {
                Margin = new WpfThickness(0, 0, 0, 18),
                Opacity = 0
            };

            // QUESTION CARD
            var questionBorder = new WpfBorder
            {
                Background = new SolidColorBrush(Color.FromArgb(242, 30, 25, 47)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(70, 155, 124, 255)),
                BorderThickness = new WpfThickness(1),
                CornerRadius = new CornerRadius(15),
                Padding = new WpfThickness(16),
                Margin = new WpfThickness(0, 0, 0, 8),
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                MaxWidth = 420
            };

            if (string.IsNullOrEmpty(conversation.Question))
            {
                questionBorder.Visibility = Visibility.Collapsed;
            }

            var questionStack = new WpfStackPanel();
            var questionLabel = new WpfTextBlock
            {
                Text = isVoiceCall ? "🎙️ VOICE QUESTION" : "YOU", // Voice ke liye alag label dikhega
                Foreground = new SolidColorBrush(Color.FromRgb(155, 124, 255)),
                FontSize = 10,
                FontWeight = WpfFontWeights.Bold
            };
            questionStack.Children.Add(questionLabel);
            questionStack.Children.Add(
                new WpfTextBlock
                {
                    Text = conversation.Question,
                    Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 255)),
                    FontSize = 14,
                    TextWrapping = WpfTextWrapping.Wrap,
                    Margin = new WpfThickness(0, 7, 0, 0)
                });
            questionBorder.Child = questionStack;

            // ANSWER CARD
            var answerBorder = new WpfBorder
            {
                Background = new SolidColorBrush(Color.FromArgb(242, 14, 28, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(65, 85, 217, 255)),
                BorderThickness = new WpfThickness(1),
                CornerRadius = new CornerRadius(15),
                Padding = new WpfThickness(16),
                Margin = new WpfThickness(0),
                HorizontalAlignment = WpfHorizontalAlignment.Left,
                MaxWidth = 420
            };

            var answerStack = new WpfStackPanel();
            var answerHeader = new WpfGrid();
            answerHeader.Children.Add(
                new WpfTextBlock
                {
                    Text = "AI ANSWER",
                    Foreground = new SolidColorBrush(Color.FromRgb(85, 217, 255)),
                    FontSize = 10,
                    FontWeight = WpfFontWeights.Bold
                });

            var copyButton = new WpfButton
            {
                Content = "Copy",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(156, 166, 183)),
                BorderThickness = new WpfThickness(0),
                Padding = new WpfThickness(5, 2, 5, 2),
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                Cursor = System.Windows.Input.Cursors.Arrow,
                Tag = conversation.Answer
            };
            copyButton.Click += CopyDynamicAnswer;
            answerHeader.Children.Add(copyButton);
            answerStack.Children.Add(answerHeader);
            answerStack.Children.Add(
                new WpfTextBlock
                {
                    Text = conversation.Answer,
                    Foreground = new SolidColorBrush(Color.FromRgb(242, 246, 252)),
                    FontSize = 14,
                    LineHeight = 23,
                    TextWrapping = WpfTextWrapping.Wrap,
                    Margin = new WpfThickness(0, 9, 0, 0)
                });
            answerBorder.Child = answerStack;

            container.Children.Add(questionBorder);
            container.Children.Add(answerBorder);

            // 🌟 ROUTING JINKAAL: Sahi stack box me card inject karna
            if (isVoiceCall)
            {
                VoiceConversationStack.Children.Add(container);
            }
            else
            {
                ConversationStack.Children.Add(container);
            }

            var fadeIn = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            container.BeginAnimation(UIElement.OpacityProperty, fadeIn);
        }


        private void CopyDynamicAnswer(
            object sender,
            RoutedEventArgs e)
        {
            if (sender is WpfButton button &&
                button.Tag is string answer)
            {
                System.Windows.Clipboard.SetText(answer);

                button.Content = "Copied";
            }
        }


        // =========================
        // CHAT · DEMO ANSWER
        // =========================

        private string GenerateDemoAnswer(string question)
        {
            if (question
                .ToLowerInvariant()
                .Contains("css"))
            {
                return
                    "CSS stands for Cascading Style Sheets. " +
                    "It is used to control the appearance and layout " +
                    "of web pages, including colors, spacing, fonts, " +
                    "animations and responsive design.";
            }

            return
                "This is a temporary demo response. " +
                "The real AI service will be connected in the next stage.";
        }


        // =========================
        // VOICE SECTION (Deepgram Live Streaming + Groq Memory AI Loopback)
        // =========================
        private async void MicButton_Click(
      object sender,
      RoutedEventArgs e)
        {
            _isListening = !_isListening;
            if (_isListening)
            {
                // Mic chalu hote hi purana buffer saaf karo
                _liveVoiceBuffer = string.Empty;
                VoiceStatusText.Text = "Streaming Live Speaker Track...";
                await _audioService.StartStreamingAsync();
            }
            else
            {
                await FinalizeVoiceQuestionAsync();
            }
        }

        private async Task FinalizeVoiceQuestionAsync()
        {
            VoiceStatusText.Text = "Closing Streaming Engine...";
            await _audioService.StopStreamingAsync();

            // --- REAL DEEPGRAM TEXT IS BACK! ---
            // Agar deepgram ne kuch capture kiya hai toh wo lo, nahi toh default message
            string finalCapturedQuestion = !string.IsNullOrWhiteSpace(_liveVoiceBuffer)
                ? _liveVoiceBuffer.Trim()
                : "Could not capture voice query.";

            // Agar sach me koi sawal mila tabhi AI ko bhejenge
            if (finalCapturedQuestion != "Could not capture voice query.")
            {
                VoiceStatusText.Text = "AI is thinking...";
                string aiVoiceAnswer = await _aiService.AskVoiceAsync(finalCapturedQuestion);

                // 🌟 ROLLING FLOW: Sahi card banakar history me daal do (Max 5)
                AddConversation(finalCapturedQuestion, aiVoiceAnswer, true);

                // Auto Scroll down
                VoiceScrollViewer.ScrollToEnd();
            }

            VoiceStatusText.Text = "Tap to speak";
            _isListening = false;
        }



        // WINDOW CONTROLS
        private void HideButton_Click(
     object sender,
     RoutedEventArgs e)
        {
            // Hide karne ke badle sirf native minimize karna taaki window handle safe rahe
            WindowState = WindowState.Minimized;
        }


        private void CloseButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            Close();
        }


        // =========================
        // CLEANUP
        // =========================

        private void MainWindow_Closed(
            object? sender,
            EventArgs e)
        {
            if (_source != null)
            {
                UnregisterHotKey(
                    _source.Handle,
                    HOTKEY_ID);

                UnregisterHotKey(_source.Handle, HOTKEY_START_ID);
                UnregisterHotKey(_source.Handle, HOTKEY_STOP_ID);


                _source.RemoveHook(HwndHook);
            }

            _mobileBridgeService.Stop();
        }


        // =========================
        // DATA
        // =========================

        private class ConversationItem
        {
            public string Question { get; set; } = "";

            public string Answer { get; set; } = "";

        }

       

        private void AddPhoneMessage(MobileMessage msg)
        {
            var card = new WpfBorder
            {
                Background = new SolidColorBrush(Color.FromArgb(220, 19, 23, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)),
                BorderThickness = new WpfThickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new WpfThickness(12),
                Margin = new WpfThickness(0, 0, 0, 10)
            };

            var stack = new WpfStackPanel();

            // Header Row (Meta details)
            var headerBlock = new WpfTextBlock
            {
                Text = $"📱 FROM PHONE • {msg.Time:HH:mm:ss} • {msg.Type.ToUpper()}",
                FontSize = 9,
                FontWeight = WpfFontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(85, 232, 154)), // Accent Green theme accent
                Margin = new WpfThickness(0, 0, 0, 6)
            };
            stack.Children.Add(headerBlock);

            if (msg.Type == "text")
            {
                var contentBlock = new WpfTextBlock
                {
                    Text = msg.TextContent,
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 255)),
                    TextWrapping = WpfTextWrapping.Wrap
                };
                stack.Children.Add(contentBlock);
            }
            else if (msg.Type == "image" && !string.IsNullOrEmpty(msg.FilePath))
            {
                try
                {
                    var img = new Image
                    {
                        MaxHeight = 180,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new WpfThickness(0, 4, 0, 4)
                    };

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(msg.FilePath);
                    bitmap.EndInit();

                    img.Source = bitmap;
                    stack.Children.Add(img);

                }
                catch
                {
                    stack.Children.Add(new WpfTextBlock { Text = $"[Error loading image: {msg.TextContent}]", Foreground = Brushes.Red });
                }
            }
            else if (msg.Type == "pdf")
            {
                var pdfStack = new WpfStackPanel { Orientation = Orientation.Horizontal, Margin = new WpfThickness(0, 4, 0, 4) };
                pdfStack.Children.Add(new WpfTextBlock { Text = "📄 ", FontSize = 16 });
                pdfStack.Children.Add(new WpfTextBlock
                {
                    Text = msg.TextContent,
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromRgb(85, 217, 255)),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                stack.Children.Add(pdfStack);
            }

            // Copy Action Button specifically integrated for easy transfer
            if (!string.IsNullOrEmpty(msg.TextContent) && msg.Type == "text")
            {
                var actionBtn = new WpfButton
                {
                    Content = "Copy",
                    Style = (Style)FindResource("GhostButtonStyle"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new WpfThickness(0, 8, 0, 0),
                    Padding = new WpfThickness(8, 4, 8, 4),
                    FontSize = 10
                };
                actionBtn.Click += (s, e) =>
                {
                    CodeInputBox.Text = msg.TextContent; // Instantly transfers raw mobile text to main AI Workspace box
                    actionBtn.Content = "Copied!";
                };
                stack.Children.Add(actionBtn);
            }

            card.Child = stack;
            PhoneBridgeStack.Children.Add(card);
            PhoneBridgeScrollViewer.ScrollToEnd(); // Automatically moves screen alignment downward on updates
        }

       

        // =========================
        // SETTINGS PANEL
        // =========================

        private void OpenSettings_Click(
            object sender,
            RoutedEventArgs e)
        {
            SettingsOverlay.Visibility = Visibility.Visible;

            var slideIn = new DoubleAnimation
            {
                From = 340,
                To = 0,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            SettingsPanelTransform.BeginAnimation(TranslateTransform.XProperty, slideIn);
        }

        private void CloseSettings_Click(
            object sender,
            RoutedEventArgs e)
        {
            var slideOut = new DoubleAnimation
            {
                From = 0,
                To = 340,
                Duration = TimeSpan.FromSeconds(0.2),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };

            slideOut.Completed += (s, e2) =>
            {
                SettingsOverlay.Visibility = Visibility.Collapsed;
            };

            SettingsPanelTransform.BeginAnimation(TranslateTransform.XProperty, slideOut);
        }


        // 🌟 VOICE GUIDE SHEET: SLIDE UP (PANEL DIKHAO)
        private void OpenVoiceGuide_Click(object sender, RoutedEventArgs e)
        {
            // DoubleAnimation laga kar panel ko niche se upar (0 position par) lekar aayenge
            var slideUp = new DoubleAnimation
            {
                From = 200,
                To = 0,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            VoiceGuideTransform.BeginAnimation(TranslateTransform.YProperty, slideUp);
        }

        // 🌟 VOICE GUIDE SHEET: SLIDE DOWN (PANEL CHHUPAO)
        private void CloseVoiceGuide_Click(object sender, RoutedEventArgs e)
        {
            // Panel ko wapas 200px niche dhakel denge taaki wo screen se bahar ho jaye
            var slideDown = new DoubleAnimation
            {
                From = 0,
                To = 200,
                Duration = TimeSpan.FromSeconds(0.2),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };

            VoiceGuideTransform.BeginAnimation(TranslateTransform.YProperty, slideDown);
        }




        // =========================
        // INSTRUCTION GUIDE CONTROLS
        // =========================
        private void OpenGuide_Click(object sender, RoutedEventArgs e)
        {
            GuideOverlay.Visibility = Visibility.Visible;
            var slideIn = new DoubleAnimation
            {
                From = 340,
                To = 0,
                Duration = TimeSpan.FromSeconds(0.25),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            GuidePanelTransform.BeginAnimation(TranslateTransform.XProperty, slideIn);
        }

        private void CloseGuide_Click(object sender, RoutedEventArgs e)
        {
            var slideOut = new DoubleAnimation
            {
                From = 0,
                To = 340,
                Duration = TimeSpan.FromSeconds(0.2),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            slideOut.Completed += (s, e2) => { GuideOverlay.Visibility = Visibility.Collapsed; };
            GuidePanelTransform.BeginAnimation(TranslateTransform.XProperty, slideOut);
        }

        private void GuideOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            CloseGuide_Click(sender, new RoutedEventArgs());
        }

        private void GuidePanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true; // Inner layout clicking propagation freeze
        }


        private void SettingsOverlay_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            // Prevent closing the settings panel when clicking the scrim/outside area.
            // Only the 'X' button should close the panel. Swallow the event to stop
            // propagation to any logic that would close the panel.
            e.Handled = true;
        }

        private void SettingsPanel_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            // Panel ke andar click karne se event scrim tak nahi pahuchna chahiye (warna band ho jayega)
            e.Handled = true;
        }

        private void GroqConnectButton_Click(object sender, RoutedEventArgs e)
        {
            bool isCurrentlyConnected = GroqConnectButton.Content.ToString() == "Disconnect";
            if (isCurrentlyConnected)
            {
                _aiService.Reset();
                GroqKeyBox.Text = "";
                GroqModelBox.Text = "";
                GroqStatusText.Text = "Not connected";
                GroqStatusText.Foreground = (System.Windows.Media.Brush)FindResource("SecondaryText");
                GroqConnectButton.Content = "Connect";
                SaveCurrentSettings();
                return;
            }

            string key = GroqKeyBox.Text.Trim();
            string model = GroqModelBox.Text.Trim(); // 👈 Modifying Model Box State Live

            if (string.IsNullOrWhiteSpace(key))
            {
                GroqStatusText.Text = "Please enter an API key first";
                return;
            }

            // Backend Service ko Configure karo
            _aiService.Configure(key, model);

            GroqStatusText.Text = "Connected";
            GroqStatusText.Foreground = (System.Windows.Media.Brush)FindResource("AccentGreen");
            GroqConnectButton.Content = "Disconnect";

            // Ab pure setup ko config file me local store save karo
            SaveCurrentSettings();
        }

        private void DeepgramConnectButton_Click(object sender, RoutedEventArgs e)
        {
            bool isCurrentlyConnected = DeepgramConnectButton.Content.ToString() == "Disconnect";
            if (isCurrentlyConnected)
            {
                _audioService.Reset();
                DeepgramKeyBox.Text = "";
                DeepgramModelBox.Text = "";
                DeepgramStatusText.Text = "Not connected";
                DeepgramStatusText.Foreground = (System.Windows.Media.Brush)FindResource("SecondaryText");
                DeepgramConnectButton.Content = "Connect";
                SaveCurrentSettings();
                return;
            }

            string key = DeepgramKeyBox.Text.Trim();
            string model = DeepgramModelBox.Text.Trim(); // 👈 Modifying Model Box State Live

            if (string.IsNullOrWhiteSpace(key))
            {
                DeepgramStatusText.Text = "Please enter an API key first";
                return;
            }

            // Backend Service ko Configure karo
            _audioService.Configure(key, model);

            DeepgramStatusText.Text = "Connected";
            DeepgramStatusText.Foreground = (System.Windows.Media.Brush)FindResource("AccentGreen");
            DeepgramConnectButton.Content = "Disconnect";

            // Ab pure setup ko config file me local store save karo
            SaveCurrentSettings();
        }

        private void SaveCurrentSettings()
        {
            // 🌟 FIX: Direct boxes se uthakar data save karo, blank values nahi jayengi!
            var data = new AppSettingsData
            {
                GroqApiKey = GroqKeyBox.Text.Trim(),
                GroqModel = GroqModelBox.Text.Trim(),
                GroqConnected = GroqConnectButton.Content.ToString() == "Disconnect",
                DeepgramApiKey = DeepgramKeyBox.Text.Trim(),
                DeepgramModel = DeepgramModelBox.Text.Trim(),
                DeepgramConnected = DeepgramConnectButton.Content.ToString() == "Disconnect"
            };
            AppSettings.Save(data);
        }


        private void LoadSavedSettings()
        {
            var data = AppSettings.Load();

            // 🔓 Groq Config Aur UI Input Restore Loop
            if (data.GroqConnected && !string.IsNullOrWhiteSpace(data.GroqApiKey))
            {
                _aiService.Configure(data.GroqApiKey, data.GroqModel);

                // 🌟 FIX: Yeh lines missing thi jo UI par text dikhayengi!
                GroqKeyBox.Text = data.GroqApiKey;
                GroqModelBox.Text = data.GroqModel;

                GroqStatusText.Text = "Connected";
                GroqStatusText.Foreground = (System.Windows.Media.Brush)FindResource("AccentGreen");
                GroqConnectButton.Content = "Disconnect";
            }

            // 🎙️ Deepgram Config Aur UI Input Restore Loop
            if (data.DeepgramConnected && !string.IsNullOrWhiteSpace(data.DeepgramApiKey))
            {
                _audioService.Configure(data.DeepgramApiKey, data.DeepgramModel);

                // 🌟 FIX: Yeh lines missing thi jo UI par text dikhayengi!
                DeepgramKeyBox.Text = data.DeepgramApiKey;
                DeepgramModelBox.Text = data.DeepgramModel;

                DeepgramStatusText.Text = "Connected";
                DeepgramStatusText.Foreground = (System.Windows.Media.Brush)FindResource("AccentGreen");
                DeepgramConnectButton.Content = "Disconnect";
            }
        }


        private async void ClipboardNotificationLoop()
        {
            // Yeh background loop hamesha chalta rahega jab tak app open hai
            while (true)
            {
                await Task.Delay(400); // Har 400ms me check karega (Bina system lag kiye instant response)

                // Agar user ne hotkey se detection chalu kiya hai tabhi aage badhega
                if (_isClipboardDetectionActive)
                {
                    // BUG PROTECTION 1: STRICT ONLY TEXT CHECK (No images, No files!)
                    if (Clipboard.ContainsText(TextDataFormat.Text) || Clipboard.ContainsText(TextDataFormat.UnicodeText))
                    {
                        string currentClipboardText = Clipboard.GetText().Trim();

                        // BUG PROTECTION 2: PREVENT DUPLICATES (Sirf tab send hoga jab NAYA text copy hoga)
                        if (!string.IsNullOrWhiteSpace(currentClipboardText) && currentClipboardText != _lastProcessedText)
                        {
                            _lastProcessedText = currentClipboardText; // Lock down text to prevent loops

                            // Direct UI textbox me data bypass karke send engine trigger karna
                            PromptBox.Text = currentClipboardText;

                            // CORE PIPELINE INTEGRATION: Tumhara existing function bina chhede run hoga!
                            SendQuestion();
                        }
                    }
                }
            }
        }


        // 🌟 INDEPENDENT NETWORK TO VOICE AI LOOP (NO TOUCH EXISTING ENGINE)
        private async void ProcessMobileToVoicePipeline(string mobileQuery)
        {
            try
            {
                // 1. Apne read-only input box me text dikhao taaki laptop screen par pata chale naya sawal aaya hai
                MobileVoiceInputMirror.Text = "Received: " + mobileQuery;
                MobileVoiceInputMirror.Foreground = new SolidColorBrush(Color.FromRgb(85, 217, 255)); // Cyan text color tint

                // 2. Direct Voice AI engine ko request bypass karo bina mic chalu kiye
                string aiAnswer = await _aiService.AskVoiceAsync(mobileQuery);

                // 3. Sahi voice section rolling stack cards me response inject karo (Max 5 memory thread track)
                AddConversation(mobileQuery, aiAnswer, true);

                // Auto Alignment Scroll System Downwards
                VoiceScrollViewer.ScrollToEnd();

                // 4. Processing khatam hone ke baad wapas standby status trigger karo
                MobileVoiceInputMirror.Text = "Awaiting secure transmission from mobile loop...";
                MobileVoiceInputMirror.Foreground = new SolidColorBrush(Color.FromRgb(91, 101, 119)); // Back to Muted Gray
            }
            catch
            {
                MobileVoiceInputMirror.Text = "Secure Transmission Pipeline Interrupted.";
                MobileVoiceInputMirror.Foreground = Brushes.Red;
            }
        }




    }
}