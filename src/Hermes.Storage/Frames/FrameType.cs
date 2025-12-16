namespace Hermes.Storage;

public enum FrameType : byte
{
    BatchBegin = 1,
    BatchCommit = 2,

    CreateTable = 10,
    CreateIndex = 11,
    UpsertRow = 12,
    DeleteRow = 13,
    Snapshot = 14,
}

