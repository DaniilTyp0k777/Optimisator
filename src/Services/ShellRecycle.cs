using System.Runtime.InteropServices;

namespace NexusOptimizer;

internal static class ShellRecycle
{
    const uint RecycleOnDelete = 0x80000;
    const uint WarnOnPermanentDelete = 0x4000;
    const uint AllowUndo = 0x40;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr context, in Guid iid, out IntPtr item);

    public static void Move(string path)
    {
        var shellItemId = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        var operationType = Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"), true)!;
        var operation = (IFileOperation)Activator.CreateInstance(operationType)!;
        IntPtr item = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, shellItemId, out item);
            var progress = new RecycleProgress();
            operation.SetOperationFlags(RecycleOnDelete | WarnOnPermanentDelete | AllowUndo);
            operation.DeleteItem(item, progress);
            operation.PerformOperations();
            if (!progress.Confirmed)
                throw new IOException("Корзина не подтвердила перемещение. Проверьте файл.");
        }
        finally
        {
            if (item != IntPtr.Zero) Marshal.Release(item);
            Marshal.ReleaseComObject(operation);
        }
    }

    // Preserve the native vtable order through PerformOperations.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(IntPtr message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr window);
        void ApplyPropertiesToItem(IntPtr item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IntPtr item, IntPtr name, IntPtr sink);
        void RenameItems(IntPtr items, IntPtr name);
        void MoveItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
        void MoveItems(IntPtr items, IntPtr folder);
        void CopyItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
        void CopyItems(IntPtr items, IntPtr folder);
        void DeleteItem(IntPtr item, IFileOperationProgressSink sink);
        void DeleteItems(IntPtr items);
        void NewItem(IntPtr folder, uint attributes, IntPtr name, IntPtr template, IntPtr sink);
        void PerformOperations();
    }
}

[ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileOperationProgressSink
{
    void StartOperations();
    void FinishOperations(int result);
    void PreRenameItem(uint flags, IntPtr item, IntPtr name);
    void PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr target);
    void PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
    void PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr target);
    void PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
    void PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr target);
    void PreDeleteItem(uint flags, IntPtr item);
    void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycled);
    void PreNewItem(uint flags, IntPtr folder, IntPtr name);
    void PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr target);
    void UpdateProgress(uint total, uint done);
    void ResetTimer();
    void PauseTimer();
    void ResumeTimer();
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class RecycleProgress : IFileOperationProgressSink
{
    public bool Confirmed { get; private set; }
    public void PreDeleteItem(uint flags, IntPtr item)
    {
        const uint recycleIfPossible = 0x80;
        if ((flags & recycleIfPossible) == 0)
            throw new OperationCanceledException("Безвозвратное удаление запрещено.");
    }

    public void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycled) =>
        Confirmed = result >= 0 && recycled != IntPtr.Zero;

    public void StartOperations() { }
    public void FinishOperations(int result) { }
    public void PreRenameItem(uint flags, IntPtr item, IntPtr name) { }
    public void PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr target) { }
    public void PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { }
    public void PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr target) { }
    public void PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { }
    public void PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr target) { }
    public void PreNewItem(uint flags, IntPtr folder, IntPtr name) { }
    public void PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr target) { }
    public void UpdateProgress(uint total, uint done) { }
    public void ResetTimer() { }
    public void PauseTimer() { }
    public void ResumeTimer() { }
}
