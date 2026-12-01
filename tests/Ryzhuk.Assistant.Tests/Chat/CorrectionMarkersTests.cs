using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>FEATR3: the closed list of correction markers at the start of an owner message.</summary>
public sealed class CorrectionMarkersTests
{
    [Theory]
    [InlineData("no")]
    [InlineData("No.")]
    [InlineData("NO!")]
    [InlineData("  no  ")]
    [InlineData("No, sbagliato")]
    [InlineData("¿No?")]
    [InlineData("\"No\" grazie")]
    [InlineData("﻿no")]
    [InlineData("no\r\nrifai")]
    [InlineData("no\0")]
    [InlineData("Nò")]
    [InlineData("sbagliato")]
    [InlineData("Sbagliato!")]
    [InlineData("SBAGLIATO, rifai")]
    [InlineData("non è così")]
    [InlineData("Non e cosi?")]
    [InlineData("NON È COSÌ")]
    [InlineData("non   è\t così")]
    [InlineData("riprova")]
    [InlineData("Riprova, per favore")]
    [InlineData("riprova.")]
    public void Marker_Counts(string text) => Assert.True(CorrectionMarkers.StartsWithCorrection(text), $"expected a correction: {text}");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Nove")]
    [InlineData("Non capisco")]
    [InlineData("Nonostante tutto")]
    [InlineData("Ti ho detto no")]
    [InlineData("Dimmi di no")]
    [InlineData("no1")]
    [InlineData("sbagliatoX")]
    [InlineData("Riprovare")]
    [InlineData("non è cosìcche")]
    [InlineData("non è")]
    [InlineData("Ciao, riprova")]
    public void Marker_DoesNotCount(string text) => Assert.False(CorrectionMarkers.StartsWithCorrection(text), $"expected no correction: {text}");

    [Fact]
    public void VeryLongInput_IsDecidedOnItsStart()
    {
        Assert.True(CorrectionMarkers.StartsWithCorrection("No. " + new string('x', 200_000)));
        Assert.False(CorrectionMarkers.StartsWithCorrection("no" + new string('x', 200_000)));
        Assert.False(CorrectionMarkers.StartsWithCorrection(new string(' ', 200_000) + "ciao"));
    }
}
