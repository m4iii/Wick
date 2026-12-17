using Wick.Devices;

namespace Wick;

// Take a local PnP snapshot without opening any receiver's battery interface.
readonly record struct Receivers(long Mouse,long Keyboard,long Mic,int MicCount,Link MicState)
{
    internal static Receivers Inspect()
    {
        var usb=Pnp.Present("USB");
        var mics=usb.Where(DjiMic.Matches).ToArray();
        return new(Hid.ReceiverArrival(true,usb),Hid.ReceiverArrival(false,usb),
            DjiMic.ReceiverArrival(usb),mics.Length,
            mics.Length switch {0=>Link.Offline,1=>DjiMic.Inspect(mics[0]),_=>Link.Multiple});
    }
}

// Fold a burst of WM_DEVICECHANGE messages into one pass on the existing
// pulse. Check once more after USB composite devices finish loading drivers.
sealed class ReceiverWatch
{
    long next,settle;
    bool pending;
    Receivers? previous;
    public void Signal(long now)
    {
        pending=true;
        settle=now+2500;
    }
    public bool Due(long now)=>now>=next && (pending || settle!=0 && now>=settle);
    public bool Begin(long now)
    {
        if(!Due(now))return previous==null;
        pending=false;
        if(now>=settle)settle=0;
        next=now+1000;
        return true;
    }
    public (bool Mouse,bool Keyboard,bool Mic) Observe(Receivers current)
    {
        var last=previous;
        previous=current;
        if(last is not {} old)return default;
        return (current.Mouse!=0 && current.Mouse!=old.Mouse,
            current.Keyboard!=0 && current.Keyboard!=old.Keyboard,
            current.MicCount!=old.MicCount || current.MicState!=old.MicState || current.Mic!=old.Mic);
    }
}
