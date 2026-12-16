namespace AudioDial;

public static class VolumeCurve
{
    const double RangeDb=60;
    public const double DefaultEncoderStepDb=0.35;
    public static bool ValidEncoderStep(double value)=>double.IsFinite(value)&&value>=0.01&&value<=6;

    public static float ToScalar(double position)=>position<=0?0:
        (float)Math.Pow(10,(-RangeDb+RangeDb*Math.Clamp(position,0,100)/100)/20);

    public static double ToPosition(float scalar)=>scalar<=0?0:
        (Math.Clamp(20*Math.Log10(scalar),-RangeDb,0)+RangeDb)/RangeDb*100;

    // Each relative detent changes the level by the same number of decibels.
    public static double StepEncoder(double position,int detents,double stepDb)=>
        Math.Clamp(position+detents*stepDb/RangeDb*100,0,100);

    public static float EndpointDb(float scalar,float min,float max)
    {
        double range=Math.Min(RangeDb,Math.Max(0,max-min));
        return scalar<=0?min:(float)(max-range+range*ToPosition(scalar)/100);
    }

    public static float EndpointScalar(float db,float min,float max)
    {
        if(db<=min||max<=min)return 0;
        double range=Math.Min(RangeDb,max-min);
        double position=Math.Clamp((db-max+range)/range*100,0,100);
        return ToScalar(position);
    }
}
