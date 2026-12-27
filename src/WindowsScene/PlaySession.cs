using helengine.character.runtime;

namespace helengine.demake.desktop;

// Time advances at physics frequency. Render frames, free camera and minimization never drive events.
internal sealed class PlaySession(CapsuleMotor motor, MotionTargets motion, SceneActions? actions,
                                   float3 spawn, float launch, float jumpInterval)
{
    const float Rad=MathF.PI/180;
    readonly int hz=motor.Settings.Frequency;
    int cooldown;
    long ticks;
    double remainder;
    bool queued;
    public double Time=>ticks/(double)hz;
    public int Crossings {get; private set;}
    public bool Closed {get; private set;}
    public bool Active=>actions!=null && Time+1e-8>=actions.Delay && !Closed;
    public float3 Center=>motor.Center;

    public void Reset()
    {
        ticks=0;
        remainder=0;
        cooldown=Crossings=0;
        queued=Closed=false;
        motor.Reset(spawn);
    }

    public void SkipWait()
    {
        if(actions!=null && !Active && !Closed) ticks=(long)Math.Ceiling(actions.Delay*hz-1e-6);
    }

    public void Advance(double elapsed,float forward,float right,ref float heading,bool jump)
    {
        queued|=jump;
        remainder+=elapsed*hz;
        double dt=1d/hz;
        while(remainder>=1-1e-9)
        {
            ticks++;
            remainder-=1;
            if(queued && motor.Grounded && cooldown==0)
            {
                float change=MathF.Max(0,launch-(float)motor.Velocity.Y);
                motor.Impulse(float3.UnitY*(motor.Settings.Mass*change));
                cooldown=checked((int)Math.Ceiling(jumpInterval*hz));
            }
            queued=false;
            float3 before=Center;
            var target=motion.Horizontal(forward,right,heading*Rad);
            var air=motion.Horizontal(forward,right,heading*Rad,airborne:true);
            motor.Advance(dt,target,air);
            if(cooldown>0)cooldown--;
            if(actions is not Passage pair || !Active)continue;
            if(pair.Close(Center,motor.Settings.Radius)){Closed=true;continue;}
            // Sweep the requested motion even if a solid wall has already stopped the capsule.
            var incoming=motor.IncomingVelocity;
            var velocity=new float3(incoming.X,motor.Velocity.Y,incoming.Z);
            var sweep=before+velocity*(float)dt;
            if(pair.Entry.TryCross(pair.Exit,before,sweep,velocity,motor.Settings.Radius,out var exit,out var speed,out float angle)
                || pair.Exit.TryCross(pair.Entry,before,sweep,velocity,motor.Settings.Radius,out exit,out speed,out angle))
            {
                motor.Relocate(exit,speed);
                heading+=angle/Rad;
                Crossings++;
            }
        }
    }

    // Ride collision runs in the cabin's coordinate frame. Transform the view and cabin together.
    public float3 Place(List<Entity> parts,float3 camera,out float turn)
    {
        turn=0;
        if(actions is not Ride ride)return camera;
        var start=ride.Route.Sample(0);
        var now=ride.Route.Sample(Math.Max(0,Time-ride.Delay));
        turn=now.Yaw-start.Yaw;
        float4.CreateFromYawPitchRoll(turn,0,0,out var rotation);
        var (s,c)=MathF.SinCos(turn);
        float3 Rotate(float3 v)=>new(c*v.X+s*v.Z,v.Y,c*v.Z-s*v.X);
        var translation=now.Position-Rotate(start.Position);
        foreach(var part in parts)
        {
            part.LocalPosition=translation;
            part.LocalOrientation=rotation;
        }
        return translation+Rotate(camera);
    }
}
