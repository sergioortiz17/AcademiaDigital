using AcademiaDigital.Domain.Services;
using Xunit;

namespace AcademiaDigital.Domain.UnitTests.Services;

public sealed class TeacherEmployeeNumberTests
{
    private readonly TeacherProfilePolicy policy = new();

    [Theory]
    [InlineData("N°_LEGAJO_LABORAL_DOCENTE .....")]
    [InlineData("legajo")]
    [InlineData("12....")]
    public void Template_text_is_rejected(string value)
        => Assert.Throws<ArgumentException>(() => policy.NormalizeEmployeeNumber(value));

    [Theory]
    [InlineData("DOC-00012", "DOC-00012")]
    [InlineData(" 4567 ", "4567")]
    public void Real_numbers_are_accepted(string value, string expected)
        => Assert.Equal(expected, policy.NormalizeEmployeeNumber(value));
}
