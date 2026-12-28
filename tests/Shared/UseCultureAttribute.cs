using System.Globalization;
using System.Reflection;
using Xunit.Sdk;

namespace HultUI.Testing;

/// <summary>
/// Runs a test, or each of a class's, in this culture whatever the machine's is, and puts the old one
/// back, also after a test that sets another itself. "" is the invariant one: a decimal point and a
/// 24-hour clock. Number and time fields follow the current culture, so a test that says what one
/// shows needs it.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class UseCultureAttribute(string name) : BeforeAfterTestAttribute
{
    private CultureInfo? _before;

    public override void Before(MethodInfo methodUnderTest)
    {
        _before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
    }

    public override void After(MethodInfo methodUnderTest) => CultureInfo.CurrentCulture = _before!;
}
