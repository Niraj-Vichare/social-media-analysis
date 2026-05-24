import grpc

import protos.generated.language.detector.v1.language_detector_pb2 as pb2
import protos.generated.language.detector.v1.language_detector_pb2_grpc as pb2_grpc


def main():
    channel = grpc.insecure_channel("localhost:50051")

    stub = pb2_grpc.LanguageDetectionServiceStub(channel)

    request = pb2.DetectLanguageRequest(
        comment_id="test-001",
        comment="मराठीत माहिती हवी आहे?"
    )

    response = stub.DetectLanguage(request)

    print(f"Language: {response.language}")
    print(f"Confidence: {response.confidence}")


if __name__ == "__main__":
    main()