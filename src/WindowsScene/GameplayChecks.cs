using helengine.character.runtime;

namespace helengine.demake.desktop;

internal static class GameplayChecks
{
    public static void Run(SceneActions? actions,PlaySession session,CapsuleMotor actor,List<Entity> carrier,
                           ref float heading,ref float tilt,Action capture)
    {
        static void Check(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException(message);
        }
        if(actions==null)throw new InvalidDataException("Scene has no timed sequence");
        double dt=1d/actor.Settings.Frequency;
        var initial=actor.Center;
        double ticks=Math.Ceiling(actions.Delay/dt-1e-6);
        session.Advance((ticks-1)*dt,0,0,ref heading,false);
        Check(!session.Active && actor.Grounded,"Premature activation or no support");
        session.Advance(dt,0,0,ref heading,false);
        Check(session.Active,"Missing activation");
        Console.WriteLine($"activation={session.Time:F3}");
        if(actions is Ride ride)
        {
            var origin=actor.Center;
            var prior=session.Place(carrier,origin,out _);
            session.Advance(1,0,0,ref heading,false);
            var point=session.Place(carrier,actor.Center,out _);
            Check((point-prior).Length()>1 && (actor.Center-origin).Length()<.01 && actor.Grounded,"Cabin transport");
            capture();
            session.Advance(.25,1,0,ref heading,false);
            Check((actor.Center-origin).Length()>.002,"Cabin walk");
            session.Advance(.05,0,0,ref heading,true);
            Check(!actor.Grounded && actor.Center.Y>origin.Y,"Cabin jump");
            session.Advance(1,0,0,ref heading,false);
            Check(actor.Grounded,"Cabin landing");
            session.Advance(18,0,0,ref heading,false);
            session.Place(carrier,actor.Center,out float turn);
            Check(Math.Abs(Math.Sin(turn))>.5,"Missing curve");
            session.Advance(45,0,0,ref heading,false);
            Check(ride.Route.Sample(session.Time-actions.Delay).Finished && actor.Grounded,"Route end");
            Console.WriteLine($"ride displacement={(point-prior).Length():F3} turn={turn:F3} end=OK");
        }
        if(actions is Passage pair)
        {
            capture();
            var yaw=heading;
            for(int i=0;i<actor.Settings.Frequency && session.Crossings==0;i++)
                session.Advance(dt,1,0,ref heading,false);
            Console.WriteLine($"crossing={session.Crossings} yaw={heading:F2} speed={actor.Velocity.Length():F3}");
            Check(session.Crossings==1 && (actor.Center-pair.Exit.Center).Length()<2 &&
                  Math.Abs(heading-yaw)>10 && actor.Velocity.Length()>.1,"Passage failed");
            session.Advance(.12,0,0,ref heading,false);
            Check(session.Crossings==1,"Immediate rebound");
            heading=pair.Exit.Yaw*180/MathF.PI+180;
            for(int i=0;i<actor.Settings.Frequency && session.Crossings==1;i++)
                session.Advance(dt,1,0,ref heading,false);
            Check(session.Crossings==2 && (actor.Center-pair.Entry.Center).Length()<2,"Return failed");
            Console.WriteLine("return=OK");
            session.Reset();
            // Approach perpendicularly. An oblique command slides along the closed wall.
            heading=pair.Entry.Yaw*180/MathF.PI-180;
            session.Advance(.5,0,0,ref heading,false);
            session.Advance(.5,1,0,ref heading,false);
            Check(session.Crossings==0 && !session.Active,"Crossed a disabled opening");
            var offset=actor.Center-pair.Entry.Center;
            var right=new float3(MathF.Sin(pair.Entry.Yaw),0,MathF.Cos(pair.Entry.Yaw));
            Check(Math.Abs((double)float3.Dot(offset,right))<pair.Entry.HalfWidth,"Missed opening laterally");
            session.SkipWait();
            session.Advance(.08,1,0,ref heading,false);
            Check(session.Crossings==1,"Missed opening while already against wall");
            Console.WriteLine("blocked approach=OK");
            actor.Relocate(pair.OutsideTrigger,float3.Zero);
            session.Advance(dt,0,0,ref heading,false);
            Check(session.Active,"The gap in the closing trigger was lost");
            actor.Relocate(pair.InsideTrigger,float3.Zero);
            session.Advance(dt,0,0,ref heading,false);
            Check(session.Closed && !session.Active,"Close trigger failed");
            session.SkipWait();
            Check(!session.Active,"Closed pair reopened");
            Console.WriteLine("closure=OK");
        }
        session.Reset();
        Check(!session.Active && session.Time==0 && session.Crossings==0 && actor.Center==initial,"Sequence reset");
        session.SkipWait();
        Check(session.Active,"Skip delay");
        Console.WriteLine("GAMEPLAY_OK");
    }
}
