using System.IO;
using Navi.Core;

namespace Navi
{
    /// <summary>
    /// data/ui.json, what the background service reads of the UI (navi_get_state, "is Navi in front?"): the newest state
    /// wins, written off the UI thread at most every 250 ms and without forcing it to the disk (every focus move changes
    /// it: holding the D-pad made ten durable writes a second on the TV's flash); <see cref="Final"/> (the app ends)
    /// writes last, synchronously and durably, so no slower write started before it can overwrite it (a stop once left
    /// {"running":true,"visible":false} behind). Any thread (<see cref="LatestFile"/>).
    /// </summary>
    sealed class UiStateFile
    {
        /// <summary>At most one write per this many ms (a burst of focus moves ends in one write of the newest state).</summary>
        public const int GapMs = 250;

        readonly LatestFile file;

        public UiStateFile(string dataDir) =>
            file = new LatestFile(Path.Combine(dataDir, Core.Api.UiProtocol.UiStateFile), GapMs, m => Diag.Note(m));

        /// <summary>Writes [json] soon unless it is what the file holds already.</summary>
        public void Write(string json) => file.Write(json);

        /// <summary>The last state (the process ends right after): written now, nothing after it.</summary>
        public void Final(string json) => file.Final(json);
    }
}
