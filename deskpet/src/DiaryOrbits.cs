using System;
using System.Windows;
using System.Windows.Media.Media3D;

namespace ZhihuPet
{
    // Each page has a stable orbit in world coordinates. Camera motion never changes the diary.
    internal sealed class DiaryOrbit
    {
        internal readonly double Radius;
        private readonly double phase, speed, aspect, cosNode, sinNode, cosTilt, sinTilt;

        internal DiaryOrbit(string id, int strength)
        {
            var random = new Random(DiarySky.Hash(id));
            int s = Math.Max(0, Math.Min(100, strength));
            // Several hundred older notes can all be pinned at exactly the same strength.
            // Spread equal strengths through their shell so they can be distinguished after rotation.
            double lane=random.NextDouble();
            Radius = s>70 ? .235+(100-s)*.0056+lane*.135 :
                s>=50 ? .555+(70-s)*.0047+lane*.091 : .755+(50-s)*.0029+lane*.09;
            phase = random.NextDouble()*Math.PI*2;
            speed = (.012 + random.NextDouble()*.004)/Math.Sqrt(Radius);
            aspect = .94 + random.NextDouble()*.06;
            double node = random.NextDouble()*Math.PI*2;
            double tilt = (random.NextDouble()-.5)*.94;
            cosNode=Math.Cos(node); sinNode=Math.Sin(node); cosTilt=Math.Cos(tilt); sinTilt=Math.Sin(tilt);
        }

        internal Point3D At(double seconds)
        {
            double angle=phase+speed*seconds;
            double u=Radius*Math.Cos(angle), v=Radius*aspect*Math.Sin(angle);
            return new Point3D(u*cosNode-v*cosTilt*sinNode, v*sinTilt, u*sinNode+v*cosTilt*cosNode);
        }
    }

    internal struct DiaryProjection
    {
        internal Point Pixel;
        internal double Depth, Perspective;
    }

    // Perspective projection with a small fixed roll like an inclined astronomical plate.
    internal struct DiaryCamera
    {
        private readonly double sinYaw,cosYaw,sinPitch,cosPitch,scale;
        private readonly Point middle;
        private const double CameraDistance=3.6, CosRoll=.97134, SinRoll=-.23770;
        internal DiaryCamera(Size viewport, double yaw, double pitch, double zoom)
        {
            sinYaw=Math.Sin(yaw); cosYaw=Math.Cos(yaw); sinPitch=Math.Sin(pitch); cosPitch=Math.Cos(pitch);
            middle=new Point(viewport.Width*.5,viewport.Height*.5);
            scale=Math.Min(viewport.Width*.415,viewport.Height*.65)*zoom;
        }
        internal DiaryProjection Project(Point3D point)
        {
            double x=point.X*cosYaw+point.Z*sinYaw, facing=point.Z*cosYaw-point.X*sinYaw;
            double y=point.Y*cosPitch-facing*sinPitch, z=point.Y*sinPitch+facing*cosPitch;
            double perspective=CameraDistance/(CameraDistance-z), k=scale*perspective;
            return new DiaryProjection {Pixel=new Point(middle.X+(x*CosRoll+y*SinRoll)*k,
                middle.Y+(x*SinRoll-y*CosRoll)*k),Depth=z,Perspective=perspective};
        }
    }
}
