namespace Wick;

// Accept detached snapshots on the UI thread. Only one background task may
// serialize and replace files. Newer pending values supersede older ones.
sealed class SnapshotWriter
{
    readonly object gate=new();
    readonly Dictionary<string,Action> pending=[];
    Task? worker;
    public void Save<T>(string name,T snapshot)=>Enqueue(name,()=>Local.Save(name,snapshot));
    internal void Enqueue(string name,Action save)
    {
        lock(gate)
        {
            pending[name]=save;
            worker??=Task.Run(Drain);
        }
    }
    async Task Drain()
    {
        while(true)
        {
            // A single discovery pass can finish in several UI callbacks.
            await Task.Delay(350).ConfigureAwait(false);
            Action[] batch;
            lock(gate)
            {
                batch=pending.Values.ToArray();
                pending.Clear();
            }
            foreach(var save in batch)
            {
                try {save();}
                catch(Exception e){Local.Error(e);}
            }
            lock(gate)
            {
                if(pending.Count!=0)continue;
                worker=null;
                return;
            }
        }
    }
    // Called after the UI has stopped accepting new changes.
    public void Flush()
    {
        Task? last;
        lock(gate)last=worker;
        last?.GetAwaiter().GetResult();
    }
}
