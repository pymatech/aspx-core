using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace System.Web.UI.WebControls
{
    public class ContentPlaceHolder : System.Web.UI.Control, System.Web.UI.INamingContainer
    {
    }

    public class PlaceHolder : System.Web.UI.Control
    {
    }

    public abstract class WebControl : System.Web.UI.Control
    {
        public string Text { get; set; } = "";
        public string CssClass { get; set; } = "";
        public string ToolTip { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public abstract override string Render();

        protected static string Attribute(string value) => HtmlEncoder.Default.Encode(value);
        protected string CssClassAttribute() => string.IsNullOrEmpty(CssClass) ? "" : $" class=\"{Attribute(CssClass)}\"";
        protected string IdAttribute() => ID.Length == 0 ? "" : $" id=\"{Attribute(ClientID)}\"";
        protected string CommonAttributes() =>
            (Enabled ? "" : " disabled=\"disabled\"") +
            (ToolTip.Length == 0 ? "" : $" title=\"{Attribute(ToolTip)}\"") + CssClassAttribute();

        /// <summary>Text is not HTML encoded, matching Web Forms; markup content is used when Text is empty.</summary>
        protected string TextOrChildren() => Text.Length > 0 ? Text : RenderChildren();

        internal override void SaveState(Dictionary<string, string> state)
        {
            base.SaveState(state);
            state["Text"] = Text;
            state["CssClass"] = CssClass;
            state["ToolTip"] = ToolTip;
            state["Enabled"] = Enabled ? "True" : "False";
        }

        internal override void LoadState(IReadOnlyDictionary<string, string> state)
        {
            base.LoadState(state);
            if (state.TryGetValue("Text", out var text)) Text = text;
            if (state.TryGetValue("CssClass", out var cssClass)) CssClass = cssClass;
            if (state.TryGetValue("ToolTip", out var toolTip)) ToolTip = toolTip;
            if (state.TryGetValue("Enabled", out var enabled)) Enabled = enabled == "True";
        }
    }

    public class Label : WebControl
    {
        public override string Render() => $"<span{IdAttribute()}{CommonAttributes()}>{TextOrChildren()}</span>";
    }

    public class TextBox : WebControl
    {
        public bool ReadOnly { get; set; }

        public override string Render() =>
            $"<input name=\"{Attribute(UniqueID)}\" type=\"text\"{IdAttribute()} value=\"{Attribute(Text)}\"" +
            $"{(ReadOnly ? " readonly=\"readonly\"" : "")}{CommonAttributes()} />";
    }

    public class Button : WebControl
    {
        public bool CausesValidation { get; set; } = true;
        public event EventHandler? Click;
        internal void RaiseClick() => Click?.Invoke(this, EventArgs.Empty);

        public override string Render() =>
            $"<input type=\"submit\" name=\"{Attribute(UniqueID)}\" value=\"{Attribute(Text)}\"{IdAttribute()}" +
            $"{(CausesValidation ? "" : " formnovalidate=\"formnovalidate\"")}{CommonAttributes()} />";
    }

    public class HyperLink : WebControl
    {
        public string NavigateUrl { get; set; } = "";
        public string Target { get; set; } = "";

        public override string Render()
        {
            var href = NavigateUrl.Length == 0 || !Enabled ? "" : $" href=\"{Attribute(ResolveUrl(NavigateUrl))}\"";
            var target = Target.Length == 0 ? "" : $" target=\"{Attribute(Target)}\"";
            return $"<a{IdAttribute()}{CommonAttributes()}{href}{target}>{TextOrChildren()}</a>";
        }

        internal override void SaveState(Dictionary<string, string> state)
        {
            base.SaveState(state);
            state["NavigateUrl"] = NavigateUrl;
        }

        internal override void LoadState(IReadOnlyDictionary<string, string> state)
        {
            base.LoadState(state);
            if (state.TryGetValue("NavigateUrl", out var url)) NavigateUrl = url;
        }
    }

    public class Image : WebControl
    {
        public string ImageUrl { get; set; } = "";
        public string AlternateText { get; set; } = "";

        public override string Render() =>
            $"<img{IdAttribute()}{CommonAttributes()} src=\"{Attribute(ResolveUrl(ImageUrl))}\" alt=\"{Attribute(AlternateText)}\" />";

        internal override void SaveState(Dictionary<string, string> state)
        {
            base.SaveState(state);
            state["ImageUrl"] = ImageUrl;
            state["AlternateText"] = AlternateText;
        }

        internal override void LoadState(IReadOnlyDictionary<string, string> state)
        {
            base.LoadState(state);
            if (state.TryGetValue("ImageUrl", out var url)) ImageUrl = url;
            if (state.TryGetValue("AlternateText", out var text)) AlternateText = text;
        }
    }

    public sealed class ListItem(string text, string value)
    {
        public string Text { get; set; } = text;
        public string Value { get; set; } = value;
    }

    public class DropDownList : WebControl
    {
        private int selectedIndex = -1;
        private string? pendingValue;
        private bool bound;

        public List<ListItem> Items { get; } = [];
        public object? DataSource { get; set; }
        public string DataTextField { get; set; } = "";
        public string DataValueField { get; set; } = "";
        public string SelectMethod { get; set; } = "";
        public string ItemType { get; set; } = "";
        internal System.Web.UI.TemplateControl? Owner { get; set; }

        public int SelectedIndex
        {
            get => Items.Count == 0 ? -1 : Math.Max(selectedIndex, 0);
            set
            {
                if (value < -1 || value >= Items.Count) throw new ArgumentOutOfRangeException(nameof(value));
                selectedIndex = value;
            }
        }

        public ListItem? SelectedItem => Items.Count == 0 ? null : Items[SelectedIndex];

        public string SelectedValue
        {
            get => SelectedItem?.Value ?? "";
            set
            {
                pendingValue = value;
                if (Items.Count > 0) Select(value);
            }
        }

        private void Select(string value)
        {
            var index = Items.FindIndex(item => item.Value == value);
            selectedIndex = index >= 0
                ? index
                : throw new ArgumentOutOfRangeException(nameof(value), $"'{ID}' has no item with value '{value}'.");
        }

        public override void DataBind()
        {
            OnDataBinding(EventArgs.Empty);
            var source = DataSource;
            if (SelectMethod.Length > 0) source = InvokeSelectMethod();
            if (source == null) return;
            if (source is not IEnumerable items)
                throw new InvalidOperationException($"The data source of '{ID}' must be enumerable.");
            Items.Clear();
            selectedIndex = -1;
            foreach (var item in items)
            {
                var value = DataValueField.Length > 0 ? DataValueField : DataTextField;
                Items.Add(new ListItem(Field(item, DataTextField.Length > 0 ? DataTextField : DataValueField), Field(item, value)));
            }
            bound = true;
            if (pendingValue != null)
            {
                Select(pendingValue);
                pendingValue = null;
            }
        }

        private static string Field(object? item, string name)
        {
            if (name.Length == 0) return Convert.ToString(item, CultureInfo.CurrentCulture) ?? "";
            var property = item?.GetType().GetProperty(name)
                ?? throw new InvalidOperationException($"Data item has no property '{name}'.");
            return Convert.ToString(property.GetValue(item), CultureInfo.CurrentCulture) ?? "";
        }

        private object? InvokeSelectMethod()
        {
            var method = Owner?.GetType().GetMethod(SelectMethod,
                Reflection.BindingFlags.Instance | Reflection.BindingFlags.Public, Type.EmptyTypes)
                ?? throw new InvalidOperationException($"A public parameterless SelectMethod '{SelectMethod}' was not found.");
            return method.Invoke(Owner, Reflection.BindingFlags.DoNotWrapExceptions, null, null, null);
        }

        internal override void OnPreRenderControl()
        {
            if (SelectMethod.Length > 0 && !bound) DataBind();
        }

        internal bool LoadPostData(string value)
        {
            var index = Items.FindIndex(item => item.Value == value);
            if (index < 0) return false;
            selectedIndex = index;
            return true;
        }

        public override string Render()
        {
            var html = new StringBuilder($"<select name=\"{Attribute(UniqueID)}\"{IdAttribute()}{CommonAttributes()}>");
            for (var i = 0; i < Items.Count; i++)
                html.Append("\n<option").Append(i == SelectedIndex ? " selected=\"selected\"" : "")
                    .Append(" value=\"").Append(Attribute(Items[i].Value)).Append("\">")
                    .Append(Attribute(Items[i].Text)).Append("</option>");
            return html.Append("\n</select>").ToString();
        }

        internal override void SaveState(Dictionary<string, string> state)
        {
            base.SaveState(state);
            state["Items"] = JsonSerializer.Serialize(Items.Select(i => new[] { i.Text, i.Value }));
            state["Selected"] = selectedIndex.ToString(CultureInfo.InvariantCulture);
            state["Bound"] = bound ? "True" : "False";
        }

        internal override void LoadState(IReadOnlyDictionary<string, string> state)
        {
            base.LoadState(state);
            if (state.TryGetValue("Items", out var items))
            {
                Items.Clear();
                Items.AddRange(JsonSerializer.Deserialize<string[][]>(items)!.Select(i => new ListItem(i[0], i[1])));
            }
            if (state.TryGetValue("Selected", out var selected)) selectedIndex = int.Parse(selected, CultureInfo.InvariantCulture);
            if (state.TryGetValue("Bound", out var wasBound)) bound = wasBound == "True";
        }
    }

    public class ListViewDataItem : System.Web.UI.Control, System.Web.UI.INamingContainer
    {
        public ListViewDataItem(int dataItemIndex, object? dataItem)
        {
            DataItemIndex = DisplayIndex = dataItemIndex;
            DataItem = dataItem;
        }

        public object? DataItem { get; }
        public int DataItemIndex { get; }
        public int DisplayIndex { get; }
    }

    /// <summary>
    /// Templated list. Its items are not kept in page state, so a postback must bind it again
    /// before rendering.
    /// </summary>
    public class ListView : System.Web.UI.Control, System.Web.UI.INamingContainer
    {
        private bool bound;
        private bool boundBeforePostBack;

        public object? DataSource { get; set; }
        public string ItemType { get; set; } = "";
        public string ItemPlaceholderID { get; set; } = "itemPlaceholder";
        internal Action<System.Web.UI.Control>? LayoutTemplate { get; set; }
        internal Action<System.Web.UI.Control>? ItemTemplate { get; set; }
        internal Action<System.Web.UI.Control>? EmptyDataTemplate { get; set; }

        public override void DataBind()
        {
            OnDataBinding(EventArgs.Empty);
            if (DataSource is not (null or IEnumerable))
                throw new InvalidOperationException($"The data source of '{ID}' must be enumerable.");
            var data = (DataSource as IEnumerable)?.Cast<object?>().ToArray() ?? [];
            Controls.Clear();
            bound = true;
            if (data.Length == 0)
            {
                EmptyDataTemplate?.Invoke(this);
            }
            else
            {
                System.Web.UI.Control target = this;
                var position = 0;
                if (LayoutTemplate != null)
                {
                    LayoutTemplate(this);
                    var placeholder = FindControl(ItemPlaceholderID)
                        ?? throw new InvalidOperationException($"'{ID}' has no item placeholder named '{ItemPlaceholderID}' in its LayoutTemplate.");
                    target = placeholder.Parent!;
                    position = target.Controls.IndexOf(placeholder);
                    target.Controls.Remove(placeholder);
                }
                for (var i = 0; i < data.Length; i++)
                {
                    var item = new ListViewDataItem(i, data[i]);
                    item.AssignAutoId("ctrl" + i.ToString(CultureInfo.InvariantCulture));
                    target.Controls.AddAt(position + i, item);
                    ItemTemplate?.Invoke(item);
                }
            }
            foreach (var child in Controls.ToArray()) child.DataBind();
        }

        public override string Render()
        {
            if (!bound && boundBeforePostBack)
                throw new NotSupportedException($"ListView '{ID}' does not persist its items; bind it again during the postback.");
            return RenderChildren();
        }

        internal override void SaveState(Dictionary<string, string> state)
        {
            base.SaveState(state);
            state["Bound"] = bound || boundBeforePostBack ? "True" : "False";
        }

        internal override void LoadState(IReadOnlyDictionary<string, string> state)
        {
            base.LoadState(state);
            boundBeforePostBack = state.TryGetValue("Bound", out var value) && value == "True";
        }
    }

    public enum ValidatorDisplay
    {
        None,
        Static,
        Dynamic
    }

    public enum ValidationDataType
    {
        String,
        Integer,
        Double,
        Date,
        Currency
    }

    public abstract class BaseValidator : WebControl
    {
        // Stands in for WebUIValidation.js: blocks submission and shows messages in the browser.
        internal const string ClientScript = """
            <script>
            (function (form) {
                var number = { Integer: /^[-+]?\d+$/, Double: /^[-+]?(\d+(\.\d*)?|\.\d+)([eE][-+]?\d+)?$/,
                    Currency: /^[-+]?(\d{1,3}(,\d{3})+|\d*)(\.\d{1,2})?$/ };
                function parse(type, value) {
                    if (type === "String") return value;
                    return number[type].test(value) && /\d/.test(value) ? Number(value.replace(/,/g, "")) : null;
                }
                form.addEventListener("submit", function (event) {
                    if (event.submitter && event.submitter.formNoValidate) return;
                    form.querySelectorAll("[data-aspx-validator]").forEach(function (message) {
                        var data = message.dataset, input = form.elements[data.aspxTarget];
                        var value = input ? input.value.trim() : "", valid = true;
                        if (data.aspxValidator === "required") valid = value !== data.aspxInitial.trim();
                        else if (value !== "") {
                            var parsed = parse(data.aspxType, value);
                            valid = parsed !== null && parsed >= parse(data.aspxType, data.aspxMin) && parsed <= parse(data.aspxType, data.aspxMax);
                        }
                        message.style.display = !valid || data.aspxDisplay !== "Dynamic" ? "" : "none";
                        message.style.visibility = valid ? "hidden" : "visible";
                        if (!valid) event.preventDefault();
                    });
                });
            })(document.currentScript.parentNode);
            </script>
            """;

        public string ControlToValidate { get; set; } = "";
        public string ErrorMessage { get; set; } = "";
        public ValidatorDisplay Display { get; set; } = ValidatorDisplay.Static;
        public bool IsValid { get; private set; } = true;

        private System.Web.UI.Control Target =>
            (ControlToValidate.Length > 0 ? NamingContainer?.FindControl(ControlToValidate) : null)
            ?? throw new InvalidOperationException($"Unable to find control id '{ControlToValidate}' referenced by the ControlToValidate property.");

        public void Validate()
        {
            var value = Target switch
            {
                TextBox box => box.Text,
                DropDownList list => list.SelectedValue,
                var other => throw new NotSupportedException($"Validation of '{other.GetType().Name}' is not supported.")
            };
            IsValid = !Enabled || EvaluateIsValid(value);
        }

        protected abstract bool EvaluateIsValid(string value);
        protected abstract string ClientAttributes();

        public override string Render()
        {
            if (Display == ValidatorDisplay.None) return "";
            var style = IsValid ? Display == ValidatorDisplay.Dynamic ? "display:none;" : "visibility:hidden;" : "";
            var message = Text.Length > 0 ? Text : ErrorMessage;
            return $"<span{IdAttribute()}{CommonAttributes()} style=\"{style}\" data-aspx-target=\"{Attribute(Target.UniqueID)}\" " +
                $"data-aspx-display=\"{Display}\" {ClientAttributes()}>{message}</span>";
        }
    }

    public class RequiredFieldValidator : BaseValidator
    {
        public string InitialValue { get; set; } = "";

        protected override bool EvaluateIsValid(string value) => value.Trim() != InitialValue.Trim();

        protected override string ClientAttributes() =>
            $"data-aspx-validator=\"required\" data-aspx-initial=\"{Attribute(InitialValue)}\"";
    }

    public class RangeValidator : BaseValidator
    {
        public ValidationDataType Type { get; set; } = ValidationDataType.String;
        public string MinimumValue { get; set; } = "";
        public string MaximumValue { get; set; } = "";

        protected override bool EvaluateIsValid(string value)
        {
            if (value.Trim().Length == 0) return true;
            var minimum = Parse(MinimumValue) ?? throw new InvalidOperationException($"MinimumValue '{MinimumValue}' is not a valid {Type}.");
            var maximum = Parse(MaximumValue) ?? throw new InvalidOperationException($"MaximumValue '{MaximumValue}' is not a valid {Type}.");
            var parsed = Parse(value);
            return parsed != null && Compare(parsed, minimum) >= 0 && Compare(parsed, maximum) <= 0;
        }

        private static int Compare(IComparable left, IComparable right) =>
            left is string text ? string.Compare(text, (string)right, StringComparison.CurrentCulture) : left.CompareTo(right);

        private IComparable? Parse(string value)
        {
            var culture = CultureInfo.CurrentCulture;
            value = value.Trim();
            switch (Type)
            {
                case ValidationDataType.String:
                    return value;
                case ValidationDataType.Integer:
                    return int.TryParse(value, NumberStyles.AllowLeadingSign, culture, out var integer) ? integer : null;
                case ValidationDataType.Double:
                    return double.TryParse(value, NumberStyles.Float, culture, out var number) ? number : null;
                case ValidationDataType.Currency:
                    var separator = value.IndexOf(culture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);
                    if (separator >= 0 && value.Length - separator - culture.NumberFormat.NumberDecimalSeparator.Length > 2) return null;
                    return decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint,
                        culture, out var money) ? money : null;
                default:
                    throw new NotSupportedException($"RangeValidator Type '{Type}' is not supported.");
            }
        }

        protected override string ClientAttributes() =>
            $"data-aspx-validator=\"range\" data-aspx-type=\"{Type}\" data-aspx-min=\"{Attribute(MinimumValue)}\" data-aspx-max=\"{Attribute(MaximumValue)}\"";
    }
}
