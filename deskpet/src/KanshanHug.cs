using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class KanshanHug
    {
        // The eight full-canvas GIF frames share the same foot position. Use one
        // viewport for the entire action so a change in hair height cannot shift it.
        private static readonly Int32Rect Viewport = new Int32Rect(0, 7, 328, 565);
        private const int FrameMs = 80;
        private const int HeldFrameMs = 240;
        internal static readonly ObjectAnimationUsingKeyFrames Motion = Load();

        private static ObjectAnimationUsingKeyFrames Load()
        {
            var animation = new ObjectAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            using (Stream stream = Art.Open("pet.kanshan.hug"))
            {
                var gif = new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frames = new BitmapSource[gif.Frames.Count];
                int time = 0;
                for (int i = 0; i < frames.Length; i++)
                {
                    frames[i] = new CroppedBitmap(gif.Frames[i], Viewport);
                    frames[i].Freeze();
                    animation.KeyFrames.Add(new DiscreteObjectKeyFrame(frames[i], TimeSpan.FromMilliseconds(time)));
                    time += i == frames.Length - 1 ? HeldFrameMs : FrameMs;
                }
                // The supplied GIF ends in the hug. Reuse its poses in reverse to
                // release the toy gently before WPF restores the original idle PNG.
                for (int i = frames.Length - 2; i >= 0; i--)
                {
                    animation.KeyFrames.Add(new DiscreteObjectKeyFrame(frames[i], TimeSpan.FromMilliseconds(time)));
                    time += FrameMs;
                }
                animation.Duration = TimeSpan.FromMilliseconds(time);
            }
            animation.Freeze();
            return animation;
        }
    }
}
