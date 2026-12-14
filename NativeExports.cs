using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Mash.GUI.MNXArchiver.Plugins.Rar;

internal static unsafe class NativeExports {
    private static readonly string ModuleVersion = MnxPluginRelease.Version;
    private const string MinimumHost = "3.1.0";
    private const string MaximumHost = "3.1.999.65535";
    private const PluginActions SupportedActions = PluginActions.Extract | PluginActions.ReadEntry;

    private static readonly PluginFormat _format = new PluginFormat(
        "rarlab.rar", "RAR", ModuleVersion, MinimumHost, MaximumHost, [".rar"],
        [new PluginFormatVersion("4.0", "526172211A0700", SupportedActions),
         new PluginFormatVersion("5.0", "526172211A070100", SupportedActions)],
        "4.0"
        );

    [UnmanagedCallersOnly(EntryPoint = "mnx_plugin_abi_version", CallConvs = [typeof(CallConvCdecl)])]
    public static uint AbiVersion() {
        return PluginProtocol.AbiVersion;
        }

    [UnmanagedCallersOnly(EntryPoint = "mnx_plugin_request", CallConvs = [typeof(CallConvCdecl)])]
    public static int Request(byte* data, int length, nint cancel, nint state, byte** response, int* responseLength) {
        return HandleRequest(data, length, new RarCancellation(cancel, state), response, responseLength, null);
        }

    [UnmanagedCallersOnly(EntryPoint = "mnx_plugin_read_entry", CallConvs = [typeof(CallConvCdecl)])]
    public static int ReadEntry(byte* data, int length, nint cancel, nint state,
        byte* destination, int destinationLength, byte** response, int* responseLength) {
        if (destinationLength < 0 || destinationLength > PluginProtocol.MaxPreviewBytes
            || (destinationLength != 0 && destination == null)) {
            return 1;
            }
        try {
            using Stream output = destinationLength == 0
                ? Stream.Null
                : new UnmanagedMemoryStream(destination, 0, destinationLength, FileAccess.Write);
            return HandleRequest(data, length, new RarCancellation(cancel, state), response, responseLength, output, destinationLength);
            }
        catch (Exception) {
            return 1;
            }
        }

    [UnmanagedCallersOnly(EntryPoint = "mnx_plugin_release", CallConvs = [typeof(CallConvCdecl)])]
    public static void Release(byte* response) {
        NativeMemory.Free(response);
        }

    private static int HandleRequest(byte* data, int length, RarCancellation cancellation,
        byte** response, int* responseLength, Stream? output, int outputLength = 0) {
        // The host owns each returned buffer until it calls mnx_plugin_release.
        if (response == null || responseLength == null) {
            return 1;
            }
        *response = null;
        *responseLength = 0;
        if (data == null || length <= 0 || length > PluginProtocol.MaxMessageBytes) {
            return 1;
            }

        try {
            PluginResponse result = Execute(new ReadOnlySpan<byte>(data, length), cancellation, output, outputLength);
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(result, PluginJson.Default.PluginResponse);
            if (payload.Length > PluginProtocol.MaxMessageBytes) {
                PluginResponse tooLarge = new PluginResponse { Error = "The RAR listing exceeds the plugin message limit." };
                payload = JsonSerializer.SerializeToUtf8Bytes(tooLarge, PluginJson.Default.PluginResponse);
                }
            byte* memory = (byte*)NativeMemory.Alloc((nuint)payload.Length);
            payload.CopyTo(new Span<byte>(memory, payload.Length));
            *response = memory;
            *responseLength = payload.Length;
            return 0;
            }
        catch (Exception) {
            return 1;
            }
        }

    private static PluginResponse Execute(ReadOnlySpan<byte> json, RarCancellation cancellation,
        Stream? output, int outputLength) {
        try {
            PluginRequest request = JsonSerializer.Deserialize(json, PluginJson.Default.PluginRequest)
                ?? throw new InvalidDataException("The plugin request must be a JSON object.");
            if (output is null && request.Operation == "describe") {
                return new PluginResponse { Format = _format };
                }
            if (!PluginProtocol.Supports(request.HostVersion, MinimumHost, MaximumHost)) {
                throw new InvalidDataException("This host release is outside the supported RAR module range.");
                }
            if (!PluginProtocol.Supports(ModuleVersion, request.MinPluginVersion, request.MaxPluginVersion)) {
                throw new InvalidDataException("This RAR module release is outside the supported host range.");
                }

            cancellation.Check();
            if (output is not null && request.Operation == "read") {
                using RarSession archive = new RarSession(request, cancellation);
                archive.Read(request, output, outputLength);
                return new PluginResponse { BytesRead = outputLength };
                }
            if (output is not null) {
                throw new InvalidDataException("The preview export accepts only entry reads.");
                }
            if (request.Operation == "negotiate") {
                return new PluginResponse();
                }
            if (request.Operation == "open") {
                using RarSession archive = new RarSession(request, cancellation);
                return new PluginResponse { Entries = archive.List() };
                }
            if (request.Operation == "extract") {
                using RarSession archive = new RarSession(request, cancellation);
                archive.Extract(request);
                return new PluginResponse();
                }
            throw new NotSupportedException("The RAR module supports browsing, extraction, and preview reads.");
            }
        catch (OperationCanceledException) {
            return new PluginResponse { Cancelled = true };
            }
        catch (Exception error) {
            return new PluginResponse { Error = error.Message };
            }
        }
    }

internal readonly unsafe struct RarCancellation(nint callback, nint state) {
    internal void Check() {
        if (callback == 0) {
            return;
            }
        delegate* unmanaged[Cdecl]<nint, int> cancel = (delegate* unmanaged[Cdecl]<nint, int>)callback;
        if (cancel(state) != 0) {
            throw new OperationCanceledException();
            }
        }
    }
