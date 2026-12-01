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

            // Dead Letter Queue
            await channel.QueueDeclareAsync(
                RabbitMqConstants.DeadLetterQueue,
                durable: true,
                exclusive: false,
                autoDelete: false);

            await channel.QueueBindAsync(
                RabbitMqConstants.DeadLetterQueue,
                RabbitMqConstants.EventsExchange,
                RabbitMqConstants.DeadLetterRoutingKey);

            // Main Queue
            var mainQueueArgs = new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = RabbitMqConstants.EventsExchange,
                ["x-dead-letter-routing-key"] = RabbitMqConstants.DeadLetterRoutingKey
            };

            await channel.QueueDeclareAsync(
                RabbitMqConstants.EventsQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: mainQueueArgs);

            await channel.QueueBindAsync(
                RabbitMqConstants.EventsQueue,
                RabbitMqConstants.EventsExchange,
                RabbitMqConstants.EventsRoutingKey);

            // Retry Queue
            var retryQueueArgs = new Dictionary<string, object?>
            {
                ["x-message-ttl"] = RabbitMqConstants.RetryDelayMilliseconds,
                ["x-dead-letter-exchange"] = RabbitMqConstants.EventsExchange,
                ["x-dead-letter-routing-key"] = RabbitMqConstants.EventsRoutingKey
            };

            await channel.QueueDeclareAsync(
                RabbitMqConstants.EventsRetryQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: retryQueueArgs);

            await channel.QueueBindAsync(
                RabbitMqConstants.EventsRetryQueue,
                RabbitMqConstants.EventsExchange,
                RabbitMqConstants.RetryRoutingKey);

            // Return from Retry Queue to Main Queue
            await channel.QueueBindAsync(
                RabbitMqConstants.EventsQueue,
                RabbitMqConstants.EventsExchange,
                RabbitMqConstants.RetryRoutingKey);
        }
    }
}
