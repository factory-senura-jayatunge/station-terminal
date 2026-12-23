namespace StationTerminal.Workflow.Configuration
{
    /// <summary>One problem found in a configuration file, with the line it is on when known.</summary>
    public sealed class ValidationIssue
    {
        public ValidationIssue(string file, int line, string message)
        {
            File = file;
            Line = line;
            Message = message;
        }

        public string File { get; private set; }
        public int Line { get; private set; }
        public string Message { get; private set; }

        public override string ToString()
        {
            return Line > 0 ? File + ":" + Line + ": " + Message : File + ": " + Message;
        }
    }
}
