using System;
using System.Collections.Generic;
using MitsubishiSlmp;

namespace SlmpStudio.Runtime
{
    internal sealed class RuntimeRecipeItem
    {
        public string PlcName { get; set; }
        public string TagName { get; set; }
        public string Address { get; set; }
        public DataType Type { get; set; }
        public string Value { get; set; }
        public int StringWords { get; set; }
    }

    internal sealed class RuntimeRecipeApplyResult
    {
        public string RecipeName { get; set; }
        public bool Success { get; set; }
        public string Message { get; set; }
        public List<RuntimeRecipeApplyStep> Steps { get; private set; }

        public RuntimeRecipeApplyResult()
        {
            Steps = new List<RuntimeRecipeApplyStep>();
        }
    }

    internal sealed class RuntimeRecipeApplyStep
    {
        public string PlcName { get; set; }
        public string Target { get; set; }
        public string Type { get; set; }
        public string Value { get; set; }
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    internal sealed class RuntimeHistoryPoint
    {
        public DateTime Time { get; set; }
        public string PlcName { get; set; }
        public string TagName { get; set; }
        public string Address { get; set; }
        public string Type { get; set; }
        public string Value { get; set; }
        public string Quality { get; set; }
    }

    internal sealed class RuntimeHistoryResult
    {
        public string PlcName { get; set; }
        public string Target { get; set; }
        public int Minutes { get; set; }
        public List<RuntimeHistoryPoint> Points { get; private set; }

        public RuntimeHistoryResult()
        {
            Points = new List<RuntimeHistoryPoint>();
        }
    }

    internal sealed class RuntimeBackupResult
    {
        public bool Success { get; set; }
        public string Path { get; set; }
        public string Message { get; set; }
        public long Bytes { get; set; }
    }
}
