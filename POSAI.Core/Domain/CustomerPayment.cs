using System;

namespace POSAI.Core.Domain;

/// <summary>Cash received against a customer's outstanding udhaar balance.</summary>
public class CustomerPayment
{
    public int      Id           { get; set; }
    public int      CustomerId   { get; set; }
    public decimal  Amount       { get; set; }
    public DateTime PaymentDate  { get; set; }
    public string?  Notes        { get; set; }
}
