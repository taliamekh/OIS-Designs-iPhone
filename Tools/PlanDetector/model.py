"""Original compact fully convolutional OIS network. No imported weights."""
import torch
from torch import nn
from torch.nn import functional as F


def block(a, b):
    return nn.Sequential(nn.Conv2d(a, b, 3, padding=1), nn.ReLU(),
                         nn.Conv2d(b, b, 3, padding=1), nn.ReLU())


class PlanDetector(nn.Module):
    def __init__(self):
        super().__init__()
        self.a = block(3, 8)
        self.b = block(8, 16)
        self.c = block(16, 24)
        self.d = block(24, 32)
        self.u = block(56, 24)
        self.v = block(40, 16)
        self.w = block(24, 12)
        self.head = nn.Conv2d(12, 20, 1)

    def forward(self, image):
        a = self.a(image)
        b = self.b(F.max_pool2d(a, 2))
        c = self.c(F.max_pool2d(b, 2))
        d = self.d(F.max_pool2d(c, 2))
        u = self.u(torch.cat((F.interpolate(d, scale_factor=2, mode='nearest'), c), 1))
        v = self.v(torch.cat((F.interpolate(u, scale_factor=2, mode='nearest'), b), 1))
        return self.head(self.w(torch.cat((F.interpolate(v, scale_factor=2, mode='nearest'), a), 1)))


class Probabilities(nn.Module):
    def __init__(self, network):
        super().__init__()
        self.network = network

    def forward(self, image):
        return torch.sigmoid(self.network(image))
