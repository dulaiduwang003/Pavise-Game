using System;
using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    // 一个 MCP 工具 名称 说明 参数结构和执行函数 执行函数返回的对象会序列化成 JSON 文本交给客户端
    internal sealed class McpTool
    {
        internal readonly string Name;
        internal readonly string Description;
        internal readonly Dictionary<string, object> InputSchema;
        internal readonly bool ReadOnly;
        internal readonly Func<McpArgs, object> Run;

        internal McpTool(string name, string description, McpSchema schema, bool readOnly, Func<McpArgs, object> run)
        {
            if (string.IsNullOrEmpty(name) || run == null) throw new ArgumentException("MCP tool needs a name and a handler");
            Name = name;
            Description = description ?? "";
            InputSchema = (schema ?? new McpSchema()).Build();
            ReadOnly = readOnly;
            Run = run;
        }

        // 按声明的参数结构检查 必填 类型 枚举 上下限和多余参数 不合规时返回原因 合规返回 null
        internal string Validate(Dictionary<string, object> args)
        {
            args = args ?? new Dictionary<string, object>(StringComparer.Ordinal);
            var properties = (Dictionary<string, object>)InputSchema["properties"];
            object requiredValue;
            if (InputSchema.TryGetValue("required", out requiredValue))
                foreach (string name in (string[])requiredValue)
                    if (!args.ContainsKey(name) || args[name] == null) return "Missing argument " + name;
            foreach (KeyValuePair<string, object> pair in args)
            {
                object declared;
                if (!properties.TryGetValue(pair.Key, out declared)) return "Unknown argument " + pair.Key;
                if (pair.Value == null) continue;
                string problem = ValidateValue(pair.Key, (Dictionary<string, object>)declared, pair.Value);
                if (problem != null) return problem;
            }
            return null;
        }

        private static string ValidateValue(string name, Dictionary<string, object> declared, object value)
        {
            switch ((string)declared["type"])
            {
            case "string":
                if (!(value is string)) return "Argument " + name + " must be a string";
                object choices;
                if (declared.TryGetValue("enum", out choices) && Array.IndexOf((string[])choices, (string)value) < 0)
                    return "Argument " + name + " must be one of: " + string.Join(", ", (string[])choices);
                return null;
            case "boolean":
                return value is bool ? null : "Argument " + name + " must be a boolean";
            case "integer":
                return IntegerProblem(name, declared, value);
            case "array":
                var list = value as List<object>;
                if (list == null) return "Argument " + name + " must be an array";
                foreach (object item in list)
                    if (!(item is double) || (double)item != Math.Floor((double)item)) return "Argument " + name + " must be an array of integers";
                return null;
            default:
                return null;
            }
        }

        private static string IntegerProblem(string name, Dictionary<string, object> declared, object value)
        {
            if (!(value is double) || (double)value != Math.Floor((double)value)) return "Argument " + name + " must be an integer";
            double number = (double)value;
            object limit;
            if (declared.TryGetValue("minimum", out limit) && number < Convert.ToDouble(limit, CultureInfo.InvariantCulture))
                return "Argument " + name + " must be at least " + Convert.ToString(limit, CultureInfo.InvariantCulture);
            if (declared.TryGetValue("maximum", out limit) && number > Convert.ToDouble(limit, CultureInfo.InvariantCulture))
                return "Argument " + name + " must be at most " + Convert.ToString(limit, CultureInfo.InvariantCulture);
            return null;
        }

        internal Dictionary<string, object> Describe()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "name", Name },
                { "description", Description },
                { "inputSchema", InputSchema },
                { "annotations", new Dictionary<string, object>(StringComparer.Ordinal)
                    { { "readOnlyHint", ReadOnly }, { "destructiveHint", false } } }
            };
        }
    }

    // 工具执行失败时抛出 协议层把消息作为 isError 结果返回 不当成协议错误
    internal sealed class McpToolException : Exception
    {
        internal McpToolException(string message) : base(message) { }
    }

    // 参数结构的简写构造器
    internal sealed class McpSchema
    {
        private readonly Dictionary<string, object> properties = new Dictionary<string, object>(StringComparer.Ordinal);
        private readonly List<string> required = new List<string>();

        internal McpSchema Str(string name, string description, bool isRequired = true, string[] choices = null)
        {
            var property = Property("string", description);
            if (choices != null) property["enum"] = choices;
            return Add(name, property, isRequired);
        }

        internal McpSchema Bool(string name, string description, bool isRequired = true)
        {
            return Add(name, Property("boolean", description), isRequired);
        }

        internal McpSchema Int(string name, string description, bool isRequired = true, int? minimum = null, int? maximum = null)
        {
            var property = Property("integer", description);
            if (minimum.HasValue) property["minimum"] = minimum.Value;
            if (maximum.HasValue) property["maximum"] = maximum.Value;
            return Add(name, property, isRequired);
        }

        internal McpSchema IntList(string name, string description, bool isRequired = true)
        {
            var property = Property("array", description);
            property["items"] = new Dictionary<string, object>(StringComparer.Ordinal) { { "type", "integer" } };
            return Add(name, property, isRequired);
        }

        internal Dictionary<string, object> Build()
        {
            var schema = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "type", "object" },
                { "properties", properties },
                { "additionalProperties", false }
            };
            if (required.Count > 0) schema["required"] = required.ToArray();
            return schema;
        }

        private static Dictionary<string, object> Property(string type, string description)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) { { "type", type }, { "description", description ?? "" } };
        }

        private McpSchema Add(string name, Dictionary<string, object> property, bool isRequired)
        {
            properties[name] = property;
            if (isRequired) required.Add(name);
            return this;
        }
    }

    // 工具参数的读取 缺少或类型不对时抛出 McpToolException
    internal sealed class McpArgs
    {
        private readonly Dictionary<string, object> values;

        internal McpArgs(Dictionary<string, object> values)
        {
            this.values = values ?? new Dictionary<string, object>(StringComparer.Ordinal);
        }

        internal bool Has(string name) { return values.ContainsKey(name) && values[name] != null; }

        internal string Str(string name)
        {
            object value = Required(name);
            var text = value as string;
            if (text == null) throw new McpToolException("Argument " + name + " must be a string");
            return text;
        }

        internal string StrOr(string name, string fallback) { return Has(name) ? Str(name) : fallback; }

        internal bool Bool(string name)
        {
            object value = Required(name);
            if (!(value is bool)) throw new McpToolException("Argument " + name + " must be a boolean");
            return (bool)value;
        }

        internal int Int(string name)
        {
            object value = Required(name);
            if (!(value is double)) throw new McpToolException("Argument " + name + " must be an integer");
            double number = (double)value;
            if (number != Math.Floor(number) || number < int.MinValue || number > int.MaxValue) throw new McpToolException("Argument " + name + " must be an integer");
            return (int)number;
        }

        internal int IntOr(string name, int fallback) { return Has(name) ? Int(name) : fallback; }

        internal List<int> IntList(string name)
        {
            var list = Required(name) as List<object>;
            if (list == null) throw new McpToolException("Argument " + name + " must be an array of integers");
            var result = new List<int>(list.Count);
            foreach (object item in list)
            {
                if (!(item is double) || (double)item != Math.Floor((double)item)) throw new McpToolException("Argument " + name + " must be an array of integers");
                result.Add(Convert.ToInt32((double)item, CultureInfo.InvariantCulture));
            }
            return result;
        }

        private object Required(string name)
        {
            object value;
            if (!values.TryGetValue(name, out value) || value == null) throw new McpToolException("Missing argument " + name);
            return value;
        }
    }

    // 只读 MCP 资源 供 resources/list 与 resources/read 暴露遥测快照与历史记录
    internal sealed class McpResource
    {
        internal readonly string Uri;
        internal readonly string Name;
        internal readonly string Description;
        internal readonly string MimeType;
        internal readonly Func<object> Read;

        internal McpResource(string uri, string name, string description, string mimeType, Func<object> read)
        {
            if (string.IsNullOrEmpty(uri) || read == null) throw new ArgumentException("MCP resource needs a URI and a reader");
            Uri = uri;
            Name = string.IsNullOrEmpty(name) ? uri : name;
            Description = description ?? "";
            MimeType = string.IsNullOrEmpty(mimeType) ? "application/json" : mimeType;
            Read = read;
        }

        internal Dictionary<string, object> Describe()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "uri", Uri },
                { "name", Name },
                { "description", Description },
                { "mimeType", MimeType }
            };
        }
    }
}
