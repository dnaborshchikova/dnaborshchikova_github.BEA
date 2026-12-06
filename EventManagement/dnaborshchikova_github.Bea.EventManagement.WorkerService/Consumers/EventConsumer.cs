using dnaborshchikova_github.Bea.EventManagement.Core.Mappers;
using dnaborshchikova_github.Bea.EventManagement.Core.Models;
using dnaborshchikova_github.Bea.EventManagement.Core.Services;
using dnaborshchikova_github.Bea.EventManagement.WorkerService.RabbitMq;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace dnaborshchikova_github.Bea.EventManagement.WorkerService.Consumers
{
    public class EventConsumer
    {
        private readonly IConnection _connection;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly ILogger<EventConsumer> _logger;
        private readonly RabbitMqQueueInitializer _rabbitMqQueueInitializer;
        private readonly ConcurrentDictionary<ulong, Task> _processingTasks = new();

        public EventConsumer(IConnection connection, IServiceScopeFactory serviceScopeFactory
            , ILogger<EventConsumer> logger, RabbitMqQueueInitializer rabbitMqQueueInitializer)
        {
            _connection = connection;
            _serviceScopeFactory = serviceScopeFactory;
            _logger = logger;
            _rabbitMqQueueInitializer = rabbitMqQueueInitializer;
        }

        public async Task StartAsync(CancellationToken token)
        {
            IChannel? channel = null;
            string? consumerTag = null;
            try
            {
                var channelOptions = new CreateChannelOptions(publisherConfirmationsEnabled: true
                    , publisherConfirmationTrackingEnabled: true);
                channel = await _connection.CreateChannelAsync(channelOptions, token);

                await _rabbitMqQueueInitializer.CreateQueueAsync(channel);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, eventArgs) =>
                {
                    var processingTask = TryProccessMessage(channel, eventArgs);
                    _processingTasks.TryAdd(eventArgs.DeliveryTag, processingTask);

                    try
                    {
                        await processingTask;
                    }
                    finally
                    {
                        _processingTasks.TryRemove(eventArgs.DeliveryTag, out Task? removedTask);
                    }
                };

                consumerTag = await channel.BasicConsumeAsync(RabbitMqConstants.EventsQueue, autoAck: false, consumer);
                _logger.LogInformation("RabbitMQ consumer started.");
                await Task.Delay(Timeout.Infinite, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                _logger.LogInformation("RabbitMQ consumer stopping...");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in RabbitMQ consumer.");
                throw;
            }
            finally
            {
                if (channel != null)
                {
                    try
                    {
                        if (channel.IsOpen && consumerTag != null)
                        {
                            await channel.BasicCancelAsync(consumerTag);
                            _logger.LogInformation("Consumer subscription cancelled.");
                        }

                        await WaitForProcessingMessagesAsync();
                    }
                    finally
                    {
                        if (channel.IsOpen)
                        {
                            await channel.CloseAsync();
                        }
                    }
                }
            }

            _logger.LogInformation("RabbitMQ consumer stopped.");
        }

        private async Task TryProccessMessage(IChannel channel, BasicDeliverEventArgs eventArgs)
        {
            Guid? eventId = null;

            try
            {
                var message = Encoding.UTF8.GetString(eventArgs.Body.ToArray());
                var cashRegisterEventDto = JsonSerializer.Deserialize<CashRegisterEventDto>(message);

                using var scope = _serviceScopeFactory.CreateScope();
                var cashRegisterEventMapper = scope.ServiceProvider.GetRequiredService<ICashRegisterEventMapper>();
                var cashRegisterEvent = cashRegisterEventMapper.ToDomain(cashRegisterEventDto);
                eventId = cashRegisterEvent.Id;

                var retryCount = GetRetryCount(eventArgs);
                _logger.LogInformation("Message received. EventId={EventId}, RetryCount={RetryCount}, DeliveryTag={DeliveryTag}"
                    , eventId, retryCount, eventArgs.DeliveryTag);

                var eventService = scope.ServiceProvider.GetRequiredService<IEventService>();
                //throw new Exception("TEST RETRY"); //TODO: удалить, оставлено для тестирования DLQ

                await eventService.SaveEventAsync(cashRegisterEvent);
                _logger.LogInformation("Event saved successfully. EventId={EventId}", eventId);

                await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
            }
            catch (DuplicateEventException ex)
            {
                _logger.LogInformation("Event is already been added. EventId={EventId}", ex.EventId);
                await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
            }
            catch (Exception ex)
            {
                var retryCount = GetRetryCount(eventArgs);
                _logger.LogError(ex, "Failed to process message. EventId={EventId}, Retry attempt: {RetryCount}/{MaxRetryCount}"
                    , eventId, retryCount, RabbitMqConstants.MaxRetryCount);

                if (retryCount < RabbitMqConstants.MaxRetryCount)
                {
                    await RetryMessageAsync(channel, eventArgs, retryCount + 1, eventId);
                }
                else
                {
                    _logger.LogError("Max retry count reached. Sending message to DLQ. MessageId={MessageId}"
                        , eventId);

                    await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
                }
            }
        }

        private async Task WaitForProcessingMessagesAsync()
        {
            while (!_processingTasks.IsEmpty)
            {
                var processingTasks = _processingTasks.Values.ToArray();
                await Task.WhenAll(processingTasks);
            }

            _logger.LogInformation("All messages processed.");
        }

        private async Task RetryMessageAsync(IChannel channel, BasicDeliverEventArgs eventArgs
            , int retryCount, Guid? eventId)
        {
            var properties = GetRetryMessageProperties(eventArgs, retryCount);

            await channel.BasicPublishAsync(exchange: string.Empty, routingKey: RabbitMqConstants.EventsRetryQueue
                , mandatory: true, basicProperties: properties, body: eventArgs.Body.ToArray());

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);

            _logger.LogInformation("Message sent to retry queue. EventId={EventId}, RetryCount={RetryCount}"
                , eventId, retryCount);
        }

        private BasicProperties GetRetryMessageProperties(BasicDeliverEventArgs eventArgs, int retryCount)
        {
            var originalProperties = eventArgs.BasicProperties;

            var headers = originalProperties.Headers != null
                ? new Dictionary<string, object?>(originalProperties.Headers)
                : new Dictionary<string, object?>();

            headers[RabbitMqConstants.RetryCountHeader] =
                Encoding.UTF8.GetBytes(retryCount.ToString());

            var properties = new BasicProperties
            {
                Persistent = true,
                Headers = headers,
                MessageId = originalProperties.MessageId,
                CorrelationId = originalProperties.CorrelationId,
                ContentType = originalProperties.ContentType,
                ContentEncoding = originalProperties.ContentEncoding,
                Type = originalProperties.Type
            };

            return properties;
        }

        private int GetRetryCount(BasicDeliverEventArgs eventArgs)
        {
            if (eventArgs.BasicProperties.Headers == null 
                || !eventArgs.BasicProperties.Headers.TryGetValue(RabbitMqConstants.RetryCountHeader, out var retryCount))
            {
                return 0;
            }

            if (retryCount is byte[] bytes && int.TryParse(UTF8Encoding.UTF8.GetString(bytes), out var count))
            {
                return count;
            }

            return 0;
        }
    }
}
