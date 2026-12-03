namespace SFA.FCT.CrossDomain.Integration.Messages.FundingAllocation.Commands
{
    using System.Collections.Generic;
    using SFA.FCT.CrossDomain.Integration.Messages.Extensions;

    public class UnParkFundingAllocationsCommand
    {
        public IEnumerable<string> FundingAllocationIds { get; set; }

        public override string ToString()
        {
            return $"Funding Ids: {FundingAllocationIds.ToCsv()}";
        }
    }
}
