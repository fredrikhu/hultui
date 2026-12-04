using System.Runtime.InteropServices;
using Xunit;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// The xdg-activation-v1 description HultUI hands libwayland. A wrong name, signature or type on
/// SDL's connection is a protocol error, which closes the connection and the app with it, and
/// nothing short of a compositor would notice; so the tables are read back against the protocol's
/// XML here. No Wayland needed.
/// </summary>
public sealed unsafe class WaylandProtocolTests
{
    [Fact]
    public void TheActivationInterfaces_MatchTheProtocol()
    {
        var seat = (nint)NativeMemory.AllocZeroed((nuint)sizeof(WlInterface));
        var surface = (nint)NativeMemory.AllocZeroed((nuint)sizeof(WlInterface));
        try
        {
            var (activationPtr, tokenPtr) = WaylandClient.BuildActivationInterfaces(seat, surface);
            var activation = (WlInterface*)activationPtr;
            var token = (WlInterface*)tokenPtr;

            Assert.Equal("xdg_activation_v1", Text(activation->Name));
            Assert.Equal(1, activation->Version);
            AssertMessages(activation->Methods, activation->MethodCount,
                ("destroy", "", [0]),
                ("get_activation_token", "n", [tokenPtr]),
                ("activate", "so", [0, surface]));
            Assert.Equal(0, activation->EventCount);

            Assert.Equal("xdg_activation_token_v1", Text(token->Name));
            Assert.Equal(1, token->Version);
            AssertMessages(token->Methods, token->MethodCount,
                ("set_serial", "uo", [0, seat]),
                ("set_app_id", "s", [0]),
                ("set_surface", "o", [surface]),
                ("commit", "", [0]),
                ("destroy", "", [0]));
            AssertMessages(token->Events, token->EventCount, ("done", "s", [0]));
        }
        finally
        {
            NativeMemory.Free((void*)seat);
            NativeMemory.Free((void*)surface);
        }
    }

    // The 64-bit layouts: the suites run 64-bit, and the interop is used only there.
    [Fact]
    public void TheStructs_HaveTheirCLayout()
    {
        Assert.Equal(24, sizeof(WlMessage));
        Assert.Equal(40, sizeof(WlInterface));
        Assert.Equal(8, sizeof(WlArgument));
    }

    private static void AssertMessages(WlMessage* messages, int count, params (string Name, string Signature, nint[] Types)[] expected)
    {
        Assert.Equal(expected.Length, count);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(expected[i].Name, Text(messages[i].Name));
            Assert.Equal(expected[i].Signature, Text(messages[i].Signature));
            // One type per argument; a message with none still has a one-element array holding 0.
            Assert.Equal(expected[i].Types, new ReadOnlySpan<nint>(messages[i].Types, expected[i].Types.Length).ToArray());
        }
    }

    private static string? Text(byte* text) => Marshal.PtrToStringUTF8((nint)text);
}
