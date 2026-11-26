using System;

namespace DLsiteMetadata.Exceptions;

public class ProductUnavailableException : Exception
{
    public bool IsHiddenByCountry { get; }

    public ProductUnavailableException(string message, bool isHiddenByCountry = false) : base(message)
    {
        IsHiddenByCountry = isHiddenByCountry;
    }

    public ProductUnavailableException(string message, Exception innerException, bool isHiddenByCountry = false)
        : base(message, innerException)
    {
        IsHiddenByCountry = isHiddenByCountry;
    }
}