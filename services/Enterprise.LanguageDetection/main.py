from concurrent import futures
import grpc

from services.language_detector import LanguageDetectorService
import protos.generated.language.detector.v1.language_detector_pb2_grpc as pb2_grpc


def serve():
    server = grpc.server(futures.ThreadPoolExecutor(max_workers=10))

    pb2_grpc.add_LanguageDetectionServiceServicer_to_server(
        LanguageDetectorService(),
        server
    )

    server.add_insecure_port("[::]:50051")
    server.start()

    print("Language Detector running on port 50051")

    server.wait_for_termination()


if __name__ == "__main__":
    serve()