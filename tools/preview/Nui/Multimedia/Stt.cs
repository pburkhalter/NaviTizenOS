using System;
using System.Collections.Generic;

// The TV's speech recognition (Tizen.Uix.Stt, Suche's „Sprechen“) does not exist in the Mac preview: the app asks the
// feature first (Tizen.System.Information says no), so it opens the phone page; a client made anyway throws.
namespace Tizen.Uix.Stt
{
    public enum State { Created = 0, Ready = 1, Recording = 2, Processing = 3, Unavailable = 4 }

    public enum RecognitionType { Free = 0, Partial = 1, Search = 2, WebSearch = 3, Map = 4 }

    public enum ResultEvent { FinalResult = 0, PartialResult = 1, Error = 2 }

    public enum Error { None = 0, OutOfMemory, IoError, InvalidParameter, TimedOut, RecorderBusy, OutOfNetwork, PermissionDenied, NotSupported, InvalidState, InvalidLanguage, EngineNotFound, OperationFailed, NotSupportedFeature, RecordingTimedOut, NoSpeech, InProgressToReady, InProgressToRecording, InProgressToProcessing, ServiceReset }

    public class RecognitionResultEventArgs
    {
        internal RecognitionResultEventArgs() { }
        public ResultEvent Result { get; internal set; }
        public IEnumerable<string> Data { get; internal set; } = new string[0];
        public int DataCount { get; internal set; }
    }

    public class StateChangedEventArgs
    {
        internal StateChangedEventArgs() { }
        public State Previous { get; internal set; }
        public State Current { get; internal set; }
    }

    public class ErrorOccurredEventArgs
    {
        internal ErrorOccurredEventArgs() { }
        public Error ErrorValue { get; internal set; }
        public string ErrorMessage { get; internal set; } = "";
    }

    public class SttClient : IDisposable
    {
        public SttClient() => throw new NotSupportedException("no speech recognition in the Mac preview");

        public event EventHandler<RecognitionResultEventArgs> RecognitionResult { add { } remove { } }
        public event EventHandler<StateChangedEventArgs> StateChanged { add { } remove { } }
        public event EventHandler<ErrorOccurredEventArgs> ErrorOccurred { add { } remove { } }

        public string DefaultLanguage => "en_US";
        public float RecordingVolume => 0f;
        public State CurrentState => State.Created;

        public IEnumerable<string> GetSupportedLanguages() => new string[0];
        public bool IsRecognitionTypeSupported(RecognitionType type) => false;
        public void Prepare() { }
        public void Unprepare() { }
        public void Start(string language, RecognitionType type) { }
        public void Stop() { }
        public void Cancel() { }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { }
    }
}
