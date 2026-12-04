namespace FundingAllocation.Tests.Coverage.Endpoints
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using Castle.Windsor;
    using Microsoft.Extensions.Configuration;
    using NServiceBus;
    using SFA.FCS.Worker.Common;

    internal static class CovEpEndpointConfigTestSupport
    {
        public static IReadOnlyCollection<Type> AllEndpointConfigTypes() =>
            typeof(global::FundingAllocation.Endpoints.BulkUpload.EndpointConfig).Assembly
                .GetTypes()
                .Where(t => typeof(IEndpointCoreConfig).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract)
                .OrderBy(t => t.FullName)
                .ToList();

        public static IConfigurationRoot Configuration(IDictionary<string, string> values = null) =>
            new ConfigurationBuilder()
                .AddInMemoryCollection(values ?? new Dictionary<string, string>
                {
                    { "CRM:ResourceId", "https://crm.cov.test" },
                    { "UseRealDate", "false" }
                })
                .Build();

        public static Conventions GetConventions(EndpointConfiguration configuration) =>
            FindInGraph<Conventions>(configuration.Conventions(), 3)
            ?? throw new InvalidOperationException("Could not locate the NServiceBus Conventions instance");

        // The container configuration callbacks registered via ContainerSettings.ConfigureContainer are only
        // invoked when the endpoint starts; locate them so they can be applied to a test container.
        public static IReadOnlyCollection<Action<IWindsorContainer>> GetContainerConfigurations(EndpointConfiguration configuration)
        {
            var settings = FindInGraph<ContainerSettings<IWindsorContainer>>(configuration, 12)
                ?? throw new InvalidOperationException("Could not locate ContainerSettings<IWindsorContainer>");

            var property = typeof(ContainerSettings<IWindsorContainer>)
                .GetProperty("ContainerConfigurations", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            return ((IEnumerable<Action<IWindsorContainer>>)property.GetValue(settings)).ToList();
        }

        public static WindsorContainer BuildContainer(EndpointConfiguration configuration)
        {
            var container = new WindsorContainer();
            foreach (var action in GetContainerConfigurations(configuration))
            {
                action(container);
            }

            return container;
        }

        private static T FindInGraph<T>(object root, int maxDepth) where T : class
        {
            var visited = new HashSet<object>(ReferenceComparer.Instance);
            var queue = new Queue<(object Node, int Depth)>();
            queue.Enqueue((root, 0));

            while (queue.Count > 0)
            {
                var (node, depth) = queue.Dequeue();
                if (node == null || !visited.Add(node))
                {
                    continue;
                }

                if (node is T match)
                {
                    return match;
                }

                var type = node.GetType();
                if (node is Delegate callback)
                {
                    if (depth < maxDepth)
                    {
                        foreach (var target in callback.GetInvocationList())
                        {
                            queue.Enqueue((target.Target, depth + 1));
                        }
                    }

                    continue;
                }

                if (depth >= maxDepth || type.IsPrimitive || node is string || node is Type || node is Delegate
                    || node is Assembly || node is MemberInfo || type.IsPointer)
                {
                    continue;
                }

                if (node is Array array)
                {
                    if (array.Rank == 1 && !type.GetElementType().IsPrimitive)
                    {
                        foreach (var element in array)
                        {
                            queue.Enqueue((element, depth + 1));
                        }
                    }

                    continue;
                }

                for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                {
                    foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (field.FieldType.IsPrimitive || field.FieldType.IsPointer || field.FieldType == typeof(string))
                        {
                            continue;
                        }

                        queue.Enqueue((field.GetValue(node), depth + 1));
                    }
                }
            }

            return null;
        }

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();

            public new bool Equals(object x, object y) => ReferenceEquals(x, y);

            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}

namespace FundingAllocation.Tests.Coverage.Endpoints.Samples.Commands
{
    public class CovEpSampleCommand
    {
    }
}

namespace FundingAllocation.Tests.Coverage.Endpoints.Samples.Messages
{
    public class CovEpSampleMessage
    {
    }
}

namespace FundingAllocation.Tests.Coverage.Endpoints.Samples
{
    public class CovEpSampleEvents
    {
    }

    public class CovEpPlainType
    {
    }
}
