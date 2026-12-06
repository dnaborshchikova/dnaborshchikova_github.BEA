namespace dnaborshchikova_github.Bea.EventManagement.WorkerService.RabbitMq
{
    public static class RabbitMqConstants
    {
        public const string EventsQueue = "send-events"; 
        public const string EventsRoutingKey = "events";

        public const string DeadLetterQueue = "send-events.dlq";
        public const string DeadLetterRoutingKey = "events.dead";

        public const string EventsExchange = "send-events.exchange";
        public const string RetryCountHeader = "x-retry-count";
        public const int MaxRetryCount = 3;

        public const string EventsRetryQueue = "send-events.retry";
        public const int RetryDelayMilliseconds = 5000;
        public const string RetryRoutingKey = "events.retry";
    }
}
