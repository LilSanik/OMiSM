namespace OMtoSMConverter
{
    /// <summary>
    /// Platform-independent progress and cancellation interface shared between WinForms and Avalonia UIs.
    /// </summary>
    public interface IConversionProgress
    {
        bool IsCancelled { get; }
        void ResetForNewTask(string taskName, int totalItems);
        void ReportProgress(int currentItem, int totalItems, string statusText);
        void ReportPhase(string statusText);
    }
}
