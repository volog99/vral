using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>EXEC1b: the deterministic complexity router. Uses the real built-in keyword lists (production defaults).</summary>
public sealed class TaskRouterTests
{
    [Fact]
    public void Code_request_routes_to_code()
    {
        var route = TaskRouter.Decide("scrivi una funzione che ordina una lista");

        Assert.Equal(ExecutorCapabilities.Code, route.Capability);
        Assert.NotEmpty(route.Reason);
    }

    [Theory]
    [InlineData("implementa il login", ExecutorCapabilities.Code)]
    [InlineData("Correggi questo BUG per favore", ExecutorCapabilities.Code)]
    [InlineData("fai un refactor del modulo", ExecutorCapabilities.Code)]
    [InlineData("servono dei test unitari per la classe", ExecutorCapabilities.Code)]
    [InlineData("fammi una ricerca approfondita sui database", ExecutorCapabilities.Research)]
    [InlineData("RICERCA sui prezzi", ExecutorCapabilities.Research)]
    [InlineData("confronta queste due librerie", ExecutorCapabilities.Research)]
    [InlineData("quali sono le fonti?", ExecutorCapabilities.Research)]
    [InlineData("pianifica la settimana", ExecutorCapabilities.Planning)]
    [InlineData("serve una ROADMAP", ExecutorCapabilities.Planning)]
    [InlineData("progetta l'architettura", ExecutorCapabilities.Planning)]
    [InlineData("rivedi questo testo", ExecutorCapabilities.Review)]
    [InlineData("fai una code review", ExecutorCapabilities.Review)]
    [InlineData("un audit del sistema", ExecutorCapabilities.Review)]
    [InlineData("Una STRATEGIA nuova", ExecutorCapabilities.Planning)]
    [InlineData("indaga sul problema", ExecutorCapabilities.Research)]
    public void Keywords_route_by_capability(string text, ExecutorCapabilities expected) =>
        Assert.Equal(expected, TaskRouter.Decide(text).Capability);

    [Fact]
    public void Accents_and_case_do_not_matter()
    {
        Assert.Equal(ExecutorCapabilities.Code, TaskRouter.Decide("FUNZIONE").Capability);
        Assert.Equal(ExecutorCapabilities.Research, TaskRouter.Decide("approfondisci l'argomento").Capability);
        // A combining accent written as a separate character is dropped, an accented letter folds to its base: both still match.
        Assert.Equal(ExecutorCapabilities.Research, TaskRouter.Decide("quali fónti usi?").Capability);
        Assert.Equal(ExecutorCapabilities.Planning, TaskRouter.Decide("progettà il sito").Capability);
    }

    [Theory]
    [InlineData("che ore sono")]
    [InlineData("grazie")]
    [InlineData("cosa significa ubiquità")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("come stai oggi?")]
    public void Simple_questions_stay_local(string text) =>
        Assert.Equal(ExecutorCapabilities.None, TaskRouter.Decide(text).Capability);

    [Fact]
    public void Keywords_match_whole_words_only()
    {
        // "bugia" contains "bug", "pianoforte" contains "piano", "scriptorium" contains "script": none is the keyword.
        Assert.Equal(ExecutorCapabilities.None, TaskRouter.Decide("dire una bugia").Capability);
        Assert.Equal(ExecutorCapabilities.None, TaskRouter.Decide("suona il pianoforte").Capability);
        Assert.Equal(ExecutorCapabilities.None, TaskRouter.Decide("visita lo scriptorium").Capability);
    }

    [Fact]
    public void Several_matches_resolve_in_a_fixed_order()
    {
        // Review beats Code ("codice" is also there) and Planning beats a bare "scrivi": the order is Review, Research, Planning, Code.
        Assert.Equal(ExecutorCapabilities.Review, TaskRouter.Decide("rivedi il codice").Capability);
        Assert.Equal(ExecutorCapabilities.Planning, TaskRouter.Decide("scrivi un piano per domani").Capability);
        Assert.Equal(ExecutorCapabilities.Research, TaskRouter.Decide("confronta la funzione A con la B").Capability);
    }

    [Fact]
    public void Long_writing_request_routes_to_writing_but_a_short_one_does_not()
    {
        var body = string.Concat(Enumerable.Repeat("una storia di famiglia tra le montagne ", 20));

        Assert.True(body.Length >= 600);
        Assert.Equal(ExecutorCapabilities.Writing, TaskRouter.Decide("redigi " + body).Capability);
        Assert.Equal(ExecutorCapabilities.Writing, TaskRouter.Decide("  Stendi " + body).Capability);
        Assert.Equal(ExecutorCapabilities.Writing, TaskRouter.Decide("scrivi " + body).Capability);
        Assert.Equal(ExecutorCapabilities.None, TaskRouter.Decide("redigi una breve nota").Capability);
        Assert.Equal(ExecutorCapabilities.None, TaskRouter.Decide("racconta " + body).Capability);
    }

    [Fact]
    public void Same_text_always_takes_the_same_route()
    {
        const string text = "pianifica e poi scrivi il codice";
        var first = TaskRouter.Decide(text);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(first, TaskRouter.Decide(text));
        }
    }

    [Fact]
    public void Not_owner_decision_is_local_and_never_an_executor()
    {
        Assert.Equal(ExecutorCapabilities.None, TaskRouter.NotOwner.Capability);
        Assert.NotEmpty(TaskRouter.NotOwner.Reason);
    }

    [Theory]
    [InlineData("scrivi una funzione\0 che ordina")]
    [InlineData("﻿scrivi una funzione")]
    [InlineData("scrivi\r\nuna\r\nfunzione")]
    [InlineData("Ꙁ 日本語 🙂 funzione 🙂")]
    [InlineData("\uD800 lone surrogate funzione")]
    public void Odd_input_does_not_throw(string text) => Assert.Null(Record.Exception(() => TaskRouter.Decide(text)));

    [Fact]
    public void A_very_long_input_does_not_throw()
    {
        var huge = new string('x', 100_000) + " funzione " + new string('y', 100_000);

        Assert.Equal(ExecutorCapabilities.Code, TaskRouter.Decide(huge).Capability);
    }

    [Fact]
    public void Reason_never_contains_the_request()
    {
        const string secret = "SENTINEL-REQUEST-TEXT-44f1";
        var route = TaskRouter.Decide("scrivi una funzione " + secret);

        Assert.DoesNotContain(secret, route.Reason, StringComparison.OrdinalIgnoreCase);
    }
}
