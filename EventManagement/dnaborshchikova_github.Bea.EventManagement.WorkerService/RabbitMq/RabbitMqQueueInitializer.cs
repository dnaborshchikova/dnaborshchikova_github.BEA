using RabbitMQ.Client;

namespace dnaborshchikova_github.Bea.EventManagement.WorkerService.RabbitMq
{
    public class RabbitMqQueueInitializer
    {
        public async Task CreateQueueAsync(IChannel channel)
        {
            await channel.ExchangeDeclareAsync(
                RabbitMqConstants.EventsExchange,
                type: ExchangeType.Direct,
                durable: true,
                autoDelete: false);

            await channel.QueueDeclareAsync(
                RabbitMqConstants.DeadLetterQueue,
                durable: true,
                exclusive: false,
                autoDelete: false);

            await channel.QueueBindAsync(
                RabbitMqConstants.DeadLetterQueue,
                RabbitMqConstants.EventsExchange,
                RabbitMqConstants.EventsRoutingKey);

            var queueArgs = new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = RabbitMqConstants.EventsExchange,
            };

            await channel.QueueDeclareAsync(
                RabbitMqConstants.EventsQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: queueArgs);

            // Retry Queue
            var retryQueueArgs = new Dictionary<string, object?>
            {
                ["x-message-ttl"] = RabbitMqConstants.RetryDelayMilliseconds,
                ["x-dead-letter-exchange"] = RabbitMqConstants.EventsExchange,
                ["x-dead-letter-routing-key"] = RabbitMqConstants.RetryRoutingKey
            };

            await channel.QueueDeclareAsync(RabbitMqConstants.EventsRetryQueue
                , durable: true, exclusive: false, autoDelete: false, arguments: retryQueueArgs);

            // Маршрут возврата из Retry Queue в основную очередь
            await channel.QueueBindAsync(
                RabbitMqConstants.EventsQueue,
                RabbitMqConstants.EventsExchange,
                RabbitMqConstants.RetryRoutingKey);
        }
    }
}
