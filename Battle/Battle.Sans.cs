namespace DeltaruneMusic;

internal sealed partial class Battle
{
    private bool refusedMercy, mercyHandled;

    private TimeSpan? dialogueClosedAt;
    private static readonly TimeSpan DialogueConfirm = TimeSpan.FromMilliseconds(32);

    private bool ShouldResumeAfterMercy(TimeSpan now, Func<Cue, bool> sees)
    {
        if (!refusedMercy && sees(Cue.Refusal))
            refusedMercy = true;

        if (!refusedMercy)
            return sees(Cue.Resume) && !sees(Cue.Spare);

        if (!sees(Cue.DialogueClosed))
        {
            dialogueClosedAt = null;
            return false;
        }

        dialogueClosedAt ??= now;
        return now - dialogueClosedAt >= DialogueConfirm;
    }
}
