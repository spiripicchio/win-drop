namespace WinDrop;

// The UI thread owns the decoded frames. Only the decoder runs on worker threads.
sealed class PhotoCache : IDisposable
{
    const long Budget=384L*1024*1024;
    readonly Dictionary<Photo,Task<Bitmap>> pending=new();
    readonly LinkedList<(Photo Photo,Bitmap Image)> frames=new();
    readonly SemaphoreSlim workers=new(2);
    long size;
    bool disposed;
    static long Cost(Bitmap b)=>(long)b.Width*b.Height*4;

    async Task<Bitmap> Decode(Photo photo)
    {
        await workers.WaitAsync();
        try { return await Task.Run(photo.Decode); }
        finally { workers.Release(); }
    }

    Task<Bitmap> Load(Photo photo)
    {
        if(!pending.TryGetValue(photo,out var task))
            pending.Add(photo,task=Decode(photo));
        return task;
    }

    // Taking ownership removes the bitmap from the cache while it is editable.
    public Bitmap? Take(Photo photo)
    {
        for(var node=frames.First;node!=null;node=node.Next)
        {
            if(node.Value.Photo!=photo) continue;
            frames.Remove(node);
            size-=Cost(node.Value.Image);
            return node.Value.Image;
        }
        return null;
    }

    public void Store(Photo photo,Bitmap bitmap)
    {
        if(disposed) { bitmap.Dispose(); return; }
        frames.AddFirst((photo,bitmap));
        size+=Cost(bitmap);
        while(size>Budget || frames.Count>8)
        {
            var old=frames.Last!.Value;
            frames.RemoveLast();
            size-=Cost(old.Image);
            old.Image.Dispose();
        }
    }

    public async Task<Bitmap> Get(Photo photo)
    {
        if(Take(photo) is Bitmap cached) return cached;
        var task=Load(photo);
        pending.Remove(photo); // Transfer ownership before the speculative continuation resumes.
        return await task;
    }

    public async void Warm(Photo photo)
    {
        if(disposed || pending.Count>=2 || pending.ContainsKey(photo) ||
            frames.Any(f=>f.Photo==photo)) return;
        var task=Load(photo);
        try
        {
            var bitmap=await task;
            if(pending.TryGetValue(photo,out var owner) && owner==task)
            { pending.Remove(photo); Store(photo,bitmap); }
        }
        catch { pending.Remove(photo); }
    }

    public void Dispose()
    {
        disposed=true;
        foreach(var frame in frames) frame.Image.Dispose();
        frames.Clear();
    }
}
