using System;
using System.Reflection;

namespace LJC.NetCoreFrameWork.SOA
{
    internal static class SOABusHelper
    {
        public static SOAContractAttribute GetContractAttribute(Type contractType)
        {
            if (contractType == null)
            {
                return null;
            }

            return (SOAContractAttribute)Attribute.GetCustomAttribute(contractType, typeof(SOAContractAttribute), true);
        }

        public static string GetContractName(SOAContractAttribute attr, Type contractType)
        {
            if (attr != null && !string.IsNullOrWhiteSpace(attr.Name))
            {
                return attr.Name.Trim();
            }

            return contractType.FullName;
        }

        public static string GetCommandName(MethodInfo method)
        {
            var attr = (SOACommandAttribute)Attribute.GetCustomAttribute(method, typeof(SOACommandAttribute), true);
            if (attr != null && !string.IsNullOrWhiteSpace(attr.Name))
            {
                return attr.Name.Trim();
            }

            return method.Name;
        }

        public static string ResolveCallCommandName(Type contractType, string commandOrMethodName)
        {
            if (contractType == null || string.IsNullOrWhiteSpace(commandOrMethodName))
            {
                return null;
            }

            foreach (var method in contractType.GetMethods())
            {
                var commandName = GetCommandName(method);
                if (string.Equals(method.Name, commandOrMethodName, StringComparison.Ordinal)
                    || string.Equals(commandName, commandOrMethodName, StringComparison.Ordinal))
                {
                    return commandName;
                }
            }

            return null;
        }

        public static bool IsCallerAllowed(SOAContractAttribute attr, int callerServiceNo)
        {
            if (attr == null || callerServiceNo <= 0)
            {
                return false;
            }

            return attr.AllowAnyCaller || callerServiceNo == attr.OwnerServiceNo;
        }
    }
}
