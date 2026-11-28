using System.Threading;

// One coalesced request, executed by the existing RWB1 worker.
internal sealed class FullRefreshRequest
{
    private int state; // 0 idle, 1 queued, 2 running
    internal int State {get{return Interlocked.CompareExchange(ref state,0,0);}}
    internal bool Pending {get{return State!=0;}}
    internal bool Queue(){return Interlocked.CompareExchange(ref state,1,0)==0;}
    internal bool Begin(bool forced){
        if(forced){Interlocked.Exchange(ref state,2);return true;}
        return Interlocked.CompareExchange(ref state,2,1)==1;
    }
    internal void Complete(){Interlocked.Exchange(ref state,0);}
    internal void Retry(){Interlocked.CompareExchange(ref state,1,2);}
    internal void Cancel(){Interlocked.Exchange(ref state,0);}
    internal static int SelfTest(){
        var request=new FullRefreshRequest();
        if(request.Begin(false)||!request.Queue()||request.Queue()||!request.Pending)return 1;
        if(!request.Begin(false)||request.State!=2||request.Queue())return 2;
        request.Retry();if(request.State!=1||!request.Begin(false))return 3;
        request.Complete();if(request.Pending||request.Begin(false))return 4;
        request.Queue();request.Cancel();if(request.Pending)return 5;
        if(!request.Begin(true)||request.State!=2)return 6;
        return 0;
    }
}
