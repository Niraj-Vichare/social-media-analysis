import argparse
import grpc

import protos.generated.content.classifier.v1.content_classifier_pb2 as pb2
import protos.generated.content.classifier.v1.content_classifier_pb2_grpc as pb2_grpc

TEST_CASES = [
    {"comment_id": "t001", "creator_id": "c001", "text": "This product is absolutely amazing, love it!"},
    {"comment_id": "t002", "creator_id": "c002", "text": "Buy followers now! Cheap likes guaranteed! DM us!"},
    {"comment_id": "t003", "creator_id": "c003", "text": "I hate everything about this, worst experience ever."},
    {"comment_id": "t004", "creator_id": "c004", "text": "Can anyone help me understand the return policy?"},
    {"comment_id": "t005", "creator_id": "c005", "text": "Click here for free money: bit.ly/scam123"},
]

def run(host: str, port: int):
    channel = grpc.insecure_channel(f"{host}:{port}")
    stub = pb2_grpc.ContentClassifierServiceStub(channel)

    print(f"\n{'='*60}")
    print(f"  ContentClassifier Test — {host}:{port}")
    print(f"{'='*60}\n")

    for tc in TEST_CASES:
        request = pb2.ClassifyRequest(
            comment_id=tc["comment_id"],
            creator_id=tc["creator_id"],
            text=tc["text"],
        )
        try:
            response = stub.Classify(request, timeout=30)
            status = "FAIL" if response.failed else "OK  "
            print(f"[{status}] {tc['comment_id']} | label={response.label:<20} conf={response.confidence:.2f} tier={response.tier_used}")
            print(f"       text: {tc['text'][:60]}\n")
            if response.failed:
                print(f"       reason: {response.reason}")
        except grpc.RpcError as e:
            print(f"[ERR ] {tc['comment_id']} | gRPC error: {e.code()} — {e.details()}\n")

if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--host", default="localhost")
    parser.add_argument("--port", type=int, default=50053)
    args = parser.parse_args()
    run(args.host, args.port)