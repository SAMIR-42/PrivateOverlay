namespace Windows.Storage.Service
{
    public class Conversation
    {
        public string Question { get; set; } = "";

        public string Answer { get; set; } = "";

        public bool IsVoice { get; set; }

        public bool IsImage { get; set; }

        public System.DateTime Time { get; set; } = System.DateTime.Now;
    }
}