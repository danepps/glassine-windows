namespace Glassine.Core.Tests;

public class AnnotationAuthorTests
{
    [Fact]
    public void ABlankAnswerIsADecisionForNoName()
    {
        Assert.Equal("Test Reader", AnnotationAuthor.FromAnswer("  Test Reader\n").Name);
        Assert.Equal(AnnotationAuthor.NoName, AnnotationAuthor.FromAnswer(" \t"));
        Assert.Null(AnnotationAuthor.NoName.Name);
        Assert.Null(AnnotationAuthor.NotAsked.Name);
        Assert.NotEqual(AnnotationAuthor.NotAsked, AnnotationAuthor.NoName);
    }

    [Fact]
    public void WhatIsStoredReadsBackTheSame()
    {
        foreach (var author in new[] { AnnotationAuthor.NotAsked, AnnotationAuthor.NoName, AnnotationAuthor.FromAnswer("Test Reader") })
            Assert.Equal(author, AnnotationAuthor.FromStored(author.Stored));
    }
}
