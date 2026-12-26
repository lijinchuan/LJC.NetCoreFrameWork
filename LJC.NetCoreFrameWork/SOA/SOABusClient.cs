using System;
using LJC.NetCoreFrameWork.EntityBuf;

namespace LJC.NetCoreFrameWork.SOA
{
    /// <summary>
    /// 总线客户端，供消费者直接调用支持总线契约的服务
    /// </summary>
    public static class SOABusClient
    {
        public static TResponse Call<TContract, TResponse>(int callerServiceNo, int targetServiceNo, string command,
            object request = null, int timeOut = 30000, string callerServiceName = null)
        {
            var contractType = typeof(TContract);
            var contractAttr = SOABusHelper.GetContractAttribute(contractType);
            if (contractAttr == null)
            {
                throw new InvalidOperationException("类型不是总线契约，未标记SOAContractAttribute:" + contractType.FullName);
            }

            if (!SOABusHelper.IsCallerAllowed(contractAttr, callerServiceNo))
            {
                throw new InvalidOperationException(string.Format("调用者服务号:{0}不允许调用契约{1}(定义者服务号:{2})",
                    callerServiceNo, SOABusHelper.GetContractName(contractAttr, contractType), contractAttr.OwnerServiceNo));
            }

            var resolvedCommand = SOABusHelper.ResolveCallCommandName(contractType, command);
            if (resolvedCommand == null)
            {
                throw new InvalidOperationException(string.Format("契约{0}中不存在命令:{1}", contractType.FullName, command));
            }

            var busRequest = new SOABusRequest
            {
                ServiceNo = targetServiceNo,
                CallerServiceNo = callerServiceNo,
                CallerServiceName = callerServiceName ?? string.Empty,
                Contract = SOABusHelper.GetContractName(contractAttr, contractType),
                ContractVersion = contractAttr.Version,
                Command = resolvedCommand,
                Payload = request == null ? null : EntityBufCore.Serialize(request),
                RequestTime = DateTime.Now
            };

            return ESBClient.DoBusRequest<TResponse>(busRequest, timeOut);
        }
    }
}
