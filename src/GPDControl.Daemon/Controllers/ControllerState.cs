namespace GPDControl.Daemon.Controllers;

public sealed class ControllerState
{
    public float LsX;
    public float LsY;
    public float RsX;
    public float RsY;
    public float Lt;
    public float Rt;
    public float HatX;
    public float HatY;

    public bool A;
    public bool B;
    public bool X;
    public bool Y;
    public bool Lb;
    public bool Rb;
    public bool Start;
    public bool Select;
    public bool Mode;
    public bool Ls;
    public bool Rs;
    public bool Share;
    public bool ExtraL1;
    public bool ExtraR1;
    public bool TouchpadClick;

    public bool TouchActive;
    public float TouchX;
    public float TouchY;

    public bool NintendoAb;

    public float GyroX;
    public float GyroY;
    public float GyroZ;
    public float AccelX;
    public float AccelY;
    public float AccelZ;
    public long ImuTimestampNs;

    /// <summary>
    /// Shallow copy of the current state. Used to apply rear-button targets
    /// without disturbing the physical button state.
    /// </summary>
    public ControllerState Clone() => (ControllerState)MemberwiseClone();

    public void Reset()
    {
        LsX = LsY = RsX = RsY = 0;
        Lt = Rt = 0;
        HatX = HatY = 0;
        A = B = X = Y = false;
        Lb = Rb = Start = Select = Mode = Ls = Rs = Share = ExtraL1 = ExtraR1 = TouchpadClick = false;
        TouchActive = false;
        TouchX = TouchY = 0;
        GyroX = GyroY = GyroZ = 0;
        AccelX = AccelY = AccelZ = 0;
        ImuTimestampNs = 0;
    }
}
