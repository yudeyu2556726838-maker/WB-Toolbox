using System;
using System.Globalization;

namespace WBToolbox.Native.Core
{
    // One standard, immediate-execution calculator per panel. Keep the input
    // as text while editing so a trailing decimal separator is not lost.
    internal sealed class Calculator
    {
        private enum State { Editing, Operator, Result, Error }
        private State state;
        private decimal left;
        private string operation;
        private string repeatOperation;
        private decimal repeatRight;

        internal string Display { get; private set; }
        internal string Expression { get; private set; }
        internal bool HasError { get { return state == State.Error; } }

        internal Calculator()
        {
            Clear();
        }

        private void Clear()
        {
            Display = "0";
            Expression = string.Empty;
            operation = repeatOperation = null;
            state = State.Editing;
        }

        private static string Format(decimal value)
        {
            return value.ToString("0.############################", CultureInfo.InvariantCulture);
        }

        internal void Press(string key)
        {
            if (key == "C")
            {
                Clear();
                return;
            }
            bool digit = key.Length == 1 && key[0] >= '0' && key[0] <= '9';
            if (HasError)
            {
                if (!digit && key != "." && key != "⌫") return;
                Clear();
            }
            if (digit || key == ".")
            {
                if (state != State.Editing)
                {
                    if (operation == null) Clear();
                    Display = "0";
                    state = State.Editing;
                }
                if (key == ".")
                {
                    if (!Display.Contains(".")) Display += ".";
                }
                else if (Display == "0" || Display == "-0")
                    Display = Display.Replace("0", key);
                else if (Display.Replace("-", "").Replace(".", "").TrimStart('0').Length < 28 &&
                    (!Display.Contains(".") || Display.Length - Display.IndexOf('.') <= 28))
                    Display += key;
                return;
            }
            if (key == "⌫")
            {
                if (state != State.Editing) return;
                Display = Display.Substring(0, Display.Length - 1);
                if (Display.Length == 0 || Display == "-") Display = "0";
                return;
            }
            if (key == "±")
            {
                if (state == State.Operator) Display = "0";
                Display = Display.StartsWith("-") ? Display.Substring(1) : "-" + Display;
                if (operation == null) Expression = string.Empty;
                repeatOperation = null;
                state = State.Editing;
                return;
            }

            try
            {
                decimal value = decimal.Parse(Display, CultureInfo.InvariantCulture);
                if (key == "%")
                {
                    // Adding/subtracting a percentage is relative to the left operand.
                    decimal factor = operation == "+" || operation == "−" ? left : 1m;
                    Display = Format(factor * (value / 100m));
                    Expression = operation == null ? Format(value) + "%" : Format(left) + " " + operation;
                    repeatOperation = null;
                    state = State.Result;
                }
                else if (key == "=")
                {
                    if (operation != null)
                    {
                        repeatOperation = operation;
                        repeatRight = value;
                    }
                    else if (repeatOperation != null) left = value;
                    else return;
                    Expression = Format(left) + " " + repeatOperation + " " + Format(repeatRight) + " =";
                    Display = Format(Calculate(left, repeatOperation, repeatRight));
                    operation = null;
                    state = State.Result;
                }
                else if (key == "+" || key == "−" || key == "×" || key == "÷")
                {
                    if (operation != null && state != State.Operator)
                        value = Calculate(left, operation, value);
                    left = value;
                    operation = key;
                    repeatOperation = null;
                    Display = Format(value);
                    Expression = Display + " " + key;
                    state = State.Operator;
                }
            }
            catch (ArithmeticException error)
            {
                Display = error is DivideByZeroException ? "不能除以零" : "数值超出范围";
                state = State.Error;
            }
        }

        private static decimal Calculate(decimal a, string op, decimal b)
        {
            switch (op)
            {
                case "+": return a + b;
                case "−": return a - b;
                case "×": return a * b;
                case "÷": return a / b;
                default: throw new ArgumentException("未知运算符", "op");
            }
        }
    }
}
