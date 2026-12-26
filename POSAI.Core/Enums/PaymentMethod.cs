namespace POSAI.Core.Enums;

/// <summary>How a bill was paid. Credit = full udhaar. Mixed = part cash, part credit.</summary>
public enum PaymentMethod
{
    Cash = 0,
    Card = 1,
    Credit = 2,
    Mixed = 3
}
