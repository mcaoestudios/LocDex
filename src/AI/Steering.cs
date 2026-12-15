namespace LocDex;

// Each job owns one mailbox. Only an in-flight HTTP completion is interrupted.
// Running tools, completed results and the job's deadline stay intact.
internal sealed class Steering
{
    readonly object gate=new();
    readonly List<Turn> pending=[];
    CancellationTokenSource? completion;
    bool finished;
    internal bool Pending {get{lock(gate)return pending.Count!=0;}}
    internal bool Offer(Turn input){
        CancellationTokenSource? stream;
        lock(gate){
            if(finished)return false;
            pending.Add(input);
            stream=completion;
        }
        try{stream?.Cancel();}catch(ObjectDisposedException){}
        return true;
    }

    internal Turn[] Begin(CancellationTokenSource stream){
        lock(gate){
            completion=stream;
            var batch=pending.ToArray();
            pending.Clear();
            return batch;
        }
    }
    internal bool End(bool last){
        lock(gate){
            completion=null;
            if(pending.Count>0)return true;
            finished=last;
            return false;
        }
    }
}
