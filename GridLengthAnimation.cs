using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace WpfJavaLauncher
{
    public class GridLengthAnimation : AnimationTimeline
    {
        public override Type TargetPropertyType => typeof(GridLength);

        protected override Freezable CreateInstanceCore() => new GridLengthAnimation();

        public GridLength From
        {
            get => (GridLength)GetValue(FromProperty);
            set => SetValue(FromProperty, value);
        }

        public static readonly DependencyProperty FromProperty =
            DependencyProperty.Register("From", typeof(GridLength), typeof(GridLengthAnimation));

        public GridLength To
        {
            get => (GridLength)GetValue(ToProperty);
            set => SetValue(ToProperty, value);
        }

        public static readonly DependencyProperty ToProperty =
            DependencyProperty.Register("To", typeof(GridLength), typeof(GridLengthAnimation));

        public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
        {
            double fromVal = ((GridLength)GetValue(FromProperty)).Value;
            double toVal = ((GridLength)GetValue(ToProperty)).Value;

            if (animationClock.CurrentProgress == null) return new GridLength(0);

            double progress = animationClock.CurrentProgress.Value;
            // 使用缓动函数
            if (EasingFunction != null)
            {
                progress = EasingFunction.Ease(progress);
            }

            double currentValue = (toVal - fromVal) * progress + fromVal;
            return new GridLength(currentValue, GridUnitType.Pixel);
        }

        public IEasingFunction? EasingFunction { get; set; }
    }
}
