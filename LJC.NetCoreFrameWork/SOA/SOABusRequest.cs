using System;
using System.Collections.Generic;

namespace LJC.NetCoreFrameWork.SOA
{
    /// <summary>
    /// 总线调用请求
    /// </summary>
    public class SOABusRequest
    {
        public int ServiceNo
        {
            get;
            set;
        }

        public int CallerServiceNo
        {
            get;
            set;
        }

        public string CallerServiceName
        {
            get;
            set;
        }

        public string Contract
        {
            get;
            set;
        }

        public int ContractVersion
        {
            get;
            set;
        }

        public string Command
        {
            get;
            set;
        }

        public byte[] Payload
        {
            get;
            set;
        }

        public string ClientId
        {
            get;
            set;
        }

        public string ClientTransactionID
        {
            get;
            set;
        }

        public DateTime RequestTime
        {
            get;
            set;
        }
    }
}
