using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SherpaOnnx;

var directory = AppContext.BaseDirectory;
Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);

var config = new OfflineRecognizerConfig();
config.ModelConfig.ModelType = "nemo_transducer";
config.ModelConfig.Provider = "cpu";
config.ModelConfig.NumThreads = 4;
config.ModelConfig.Tokens = Path.Combine(directory, "tokens.txt");
config.ModelConfig.Transducer.Encoder = Path.Combine(directory, "encoder.int8.onnx");
config.ModelConfig.Transducer.Decoder = Path.Combine(directory, "decoder.int8.onnx");
config.ModelConfig.Transducer.Joiner = Path.Combine(directory, "joiner.int8.onnx");

// The first line holds vocabulary hints, one phrase per array item. An empty array keeps greedy decoding.
var hints = JsonSerializer.Deserialize<string[]>(Console.ReadLine() ?? "[]") ?? [];
string? vocabulary = null, phrases = null;
if (hints.Length > 0)
{
    vocabulary = WriteBpeVocabulary(config.ModelConfig.Tokens);
    phrases = WriteLines(Encodable(hints, config.ModelConfig.Tokens));
    config.DecodingMethod = "modified_beam_search";
    config.ModelConfig.ModelingUnit = "bpe";
    config.ModelConfig.BpeVocab = vocabulary;
    config.HotwordsFile = phrases;
    config.HotwordsScore = 2.0f;
}

using var recognizer = new OfflineRecognizer(config);
if (vocabulary != null) File.Delete(vocabulary);
if (phrases != null) File.Delete(phrases);
Console.WriteLine("ready");
while (Console.ReadLine() is { } line)
{
    try
    {
        var wav = JsonSerializer.Deserialize<byte[]>(line) ?? [];
        using var stream = recognizer.CreateStream();
        stream.AcceptWaveform(16000, ReadPcm(wav));
        recognizer.Decode(stream);
        Console.WriteLine(JsonSerializer.Serialize(new { text = stream.Result.Text }));
    }
    catch (Exception ex) when (ex is InvalidDataException or JsonException)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { error = ex.Message }));
    }
}

// The model ships without BPE scores. Token order stands in for them: earlier merges rank higher.
static string WriteBpeVocabulary(string tokens) =>
    WriteLines(File.ReadLines(tokens).Select((line, index) => $"{line[..line.LastIndexOf(' ')]}\t{-index}"));

// One phrase with a character the model does not know makes the library ignore the whole list.
static IEnumerable<string> Encodable(string[] hints, string tokens)
{
    var known = File.ReadLines(tokens).Select(line => line[..line.LastIndexOf(' ')])
        .Where(token => token.Length == 1).Select(token => token[0]).ToHashSet();
    return hints.Select(hint => string.Join(' ', new string(hint.Select(c => known.Contains(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)))
        .Where(hint => hint.Length > 1).Distinct();
}

static string WriteLines(IEnumerable<string> lines)
{
    var path = Path.GetTempFileName();
    File.WriteAllLines(path, lines, new UTF8Encoding(false));
    return path;
}

static float[] ReadPcm(ReadOnlySpan<byte> wav)
{
    if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav.Slice(8, 4).SequenceEqual("WAVE"u8))
        throw new InvalidDataException("Expected a WAV file.");

    bool pcm = false;
    for (int offset = 12; offset <= wav.Length - 8;)
    {
        var id = wav.Slice(offset, 4);
        int size = BinaryPrimitives.ReadInt32LittleEndian(wav.Slice(offset + 4, 4));
        offset += 8;
        if (size < 0 || size > wav.Length - offset)
            break;
        var data = wav.Slice(offset, size);
        if (id.SequenceEqual("fmt "u8))
        {
            pcm = size >= 16 && BinaryPrimitives.ReadUInt16LittleEndian(data) == 1
                && BinaryPrimitives.ReadUInt16LittleEndian(data[2..]) == 1
                && BinaryPrimitives.ReadInt32LittleEndian(data[4..]) == 16000
                && BinaryPrimitives.ReadUInt16LittleEndian(data[14..]) == 16;
        }
        else if (id.SequenceEqual("data"u8) && pcm && size > 0 && size % 2 == 0)
        {
            var samples = new float[size / 2];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = BinaryPrimitives.ReadInt16LittleEndian(data[(i * 2)..]) / 32768f;
            return samples;
        }
        offset += size + (size & 1);
    }
    throw new InvalidDataException("Expected 16 kHz mono PCM16 audio.");
}
