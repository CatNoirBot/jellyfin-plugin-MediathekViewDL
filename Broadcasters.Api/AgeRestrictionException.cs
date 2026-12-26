using System;

namespace Broadcasters.Api;

/// <summary>
/// The broadcaster only shows the programme in the evening and at night, until 6 o'clock. By day it names no versions of it.
/// </summary>
public sealed class AgeRestrictionException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AgeRestrictionException"/> class.
    /// </summary>
    /// <param name="age">How old one has to be. arte and the ARD only do this for 16.</param>
    public AgeRestrictionException(int age = 16)
        : base($"The programme is not shown by day, it is for people from {age}.") => Age = age;

    /// <summary>
    /// Gets how old one has to be.
    /// </summary>
    public int Age { get; }
}
