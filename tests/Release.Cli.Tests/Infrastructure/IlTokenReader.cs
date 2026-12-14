using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Emit;

namespace Release.Cli.Tests.Infrastructure;

internal static class IlTokenReader
{
    private static readonly OpCode[] SingleByteOpCodes = BuildOpCodeTable(isMultiByte: false);
    private static readonly OpCode[] MultiByteOpCodes = BuildOpCodeTable(isMultiByte: true);

    public static IEnumerable<int> ReadMetadataTokens(byte[] il)
    {
        int offset = 0;
        while (offset < il.Length)
        {
            byte code = il[offset++];
            OpCode opCode;
            if (code == 0xFE)
            {
                if (offset >= il.Length)
                {
                    yield break;
                }

                opCode = MultiByteOpCodes[il[offset++]];
            }
            else
            {
                opCode = SingleByteOpCodes[code];
            }

            switch (opCode.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    offset += 1;
                    break;
                case OperandType.InlineVar:
                    offset += 2;
                    break;
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                case OperandType.ShortInlineR:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                    offset += 4;
                    break;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                    if (offset + 4 <= il.Length)
                    {
                        yield return BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(offset, 4));
                    }

                    offset += 4;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    offset += 8;
                    break;
                case OperandType.InlineSwitch:
                    if (offset + 4 > il.Length)
                    {
                        yield break;
                    }

                    int count = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(offset, 4));
                    offset += 4 + (count * 4);
                    break;
            }
        }
    }

    private static OpCode[] BuildOpCodeTable(bool isMultiByte)
    {
        OpCode[] table = new OpCode[256];
        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is not OpCode opCode)
            {
                continue;
            }

            ushort value = unchecked((ushort)opCode.Value);
            if (isMultiByte && (value & 0xFF00) == 0xFE00)
            {
                table[value & 0x00FF] = opCode;
            }
            else if (!isMultiByte && value < 0x0100)
            {
                table[value] = opCode;
            }
        }

        return table;
    }
}
